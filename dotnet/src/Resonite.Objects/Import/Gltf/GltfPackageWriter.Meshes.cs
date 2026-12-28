using Resonite.Assets.Conversion;
using Resonite.Assets.Gltf;
using Resonite.Assets.Meshes;
using Resonite.Assets.Packages;

namespace Resonite.Objects.Import.Gltf;

public static partial class GltfPackageWriter
{
    // Converting holds under 1 kB a vertex, so the vertex limit keeps meshes in flight near 12 GB.
    private const long VerticesAtOnce = 16_000_000;

    private static readonly int MeshesAtOnce = Math.Min(Environment.ProcessorCount, 8);

    private sealed record MeshJob(int? SkinCopy, string Id, string Label, int? Skin, GltfMeshOptions Options);

    private sealed record MeshPlan(IReadOnlyList<MeshJob> Jobs, string? Warning);

    private sealed record ConvertedMesh(byte[]? Bytes, IReadOnlyList<ConversionLoss> Losses, IReadOnlyList<string> Warnings, int BlendShapes, IReadOnlyList<int> Joints, string? Refusal);

    private static List<MeshCopies> WriteMeshes(GltfFile file, GltfPackageOptions options, ResonitePackageWriter package, List<ConversionLoss> losses, List<string> refusals, List<string> warnings)
    {
        IReadOnlyDictionary<int, SortedSet<int>> placingSkins = GltfMeshCopies.PlacingSkins(file);
        List<MeshPlan> plans = [.. Enumerable.Range(0, file.Count("meshes")).Select(mesh => Plan(file, mesh, placingSkins.GetValueOrDefault(mesh) ?? [], options))];
        using IEnumerator<ConvertedMesh> converted = InOrder(plans.SelectMany(plan => plan.Jobs), job => ConvertMesh(file, job, options), job => VertexCount(file, job.Options.MeshIndex!.Value)).GetEnumerator();
        var meshes = new List<MeshCopies>();
        foreach (MeshPlan plan in plans)
        {
            var copies = new MeshCopies();
            foreach (MeshJob job in plan.Jobs)
            {
                converted.MoveNext();
                ConvertedMesh mesh = converted.Current;
                if (mesh.Refusal is not null)
                {
                    refusals.Add(mesh.Refusal);
                    continue;
                }
                var written = new WrittenMesh(job.Id, job.Label, PackageLayout.AssetUrl(package.WriteAsset(mesh.Bytes!)), mesh.BlendShapes, mesh.Joints);
                losses.AddRange(mesh.Losses);
                warnings.AddRange(mesh.Warnings);
                if (job.SkinCopy is int skin)
                    copies.BySkin[skin] = written;
                else
                    copies.Shared = written;
            }
            if (plan.Warning is not null)
                warnings.Add(plan.Warning);
            meshes.Add(copies);
        }
        return meshes;
    }

    private static MeshPlan Plan(GltfFile file, int meshIndex, SortedSet<int> skins, GltfPackageOptions options)
    {
        string label = Label(file.Item("meshes", meshIndex), "mesh", meshIndex);
        if (skins.Count <= 1 || !GltfMeshCopies.HasJoints(file, meshIndex))
        {
            int? onlySkin = skins.Count == 1 && skins.Min != GltfMeshOptions.NoSkin ? skins.Min : null;
            // NoSkin spares the conversion a search of every node for a skin that none of them has.
            int? conversionSkin = skins.All(skin => skin == GltfMeshOptions.NoSkin) ? GltfMeshOptions.NoSkin : onlySkin;
            return new MeshPlan([new MeshJob(null, $"mesh_{Number(meshIndex)}", label, onlySkin, WithMesh(options.Mesh, meshIndex, conversionSkin, options.Mesh.AllowedLosses))], null);
        }

        var jobs = new List<MeshJob>();
        foreach (int skin in skins)
        {
            IReadOnlyCollection<string> allowed = skin == GltfMeshOptions.NoSkin ? [.. options.Mesh.AllowedLosses.Append(GltfToMesh.UnskinnedJoints).Distinct()] : options.Mesh.AllowedLosses;
            string id = skin == GltfMeshOptions.NoSkin ? $"mesh_{Number(meshIndex)}_no_skin" : $"mesh_{Number(meshIndex)}_skin_{Number(skin)}";
            string copyLabel = $"{label} ({(skin == GltfMeshOptions.NoSkin ? "no skin" : Label(file.Item("skins", skin), "skin", skin))})";
            jobs.Add(new MeshJob(skin, id, copyLabel, skin == GltfMeshOptions.NoSkin ? null : skin, WithMesh(options.Mesh, meshIndex, skin, allowed)));
        }
        string skinList = string.Join(", ", skins.Where(skin => skin != GltfMeshOptions.NoSkin).Select(skin => Label(file.Item("skins", skin), "skin", skin)));
        return new MeshPlan(jobs, $"{GltfReportFindings.MeshWrittenPerSkin}: mesh {label} is placed with {skinList}{(skins.Contains(GltfMeshOptions.NoSkin) ? " and without a skin" : "")}, and is written once for each, {Number(skins.Count)} MeshX assets{(skins.Contains(GltfMeshOptions.NoSkin) ? "; the copy without a skin holds no bones, which a node without a skin does not use, and the skinned copies keep them" : "")}");
    }

    private static ConvertedMesh ConvertMesh(GltfFile file, MeshJob job, GltfPackageOptions options)
    {
        GltfMeshConversion conversion;
        try
        {
            conversion = GltfToMesh.Convert(file, job.Options);
        }
        catch (LossRefusedException refused)
        {
            return new ConvertedMesh(null, [], [], 0, [], $"{job.Label}: {refused.Message} Accept them with their names in Mesh.AllowedLosses.");
        }

        IReadOnlyList<int> joints = conversion.Mesh.Bones.Count > 0 && job.Skin is int bound
            ? [.. file.Item("skins", bound).GetProperty("joints").EnumerateArray().Select(joint => joint.GetInt32())]
            : [];
        return new ConvertedMesh(MeshXFormat.ToArray(conversion.Mesh, options.MeshEncoding), conversion.Losses,
            [.. conversion.Warnings.Where(warning => !warning.Contains(" is converted alone;", StringComparison.Ordinal))], conversion.Mesh.BlendShapes.Count, joints, null);
    }

    private static long VertexCount(GltfFile file, int meshIndex) =>
        DrawnPrimitives(file, meshIndex).Select(primitive => primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()).Distinct().Sum(accessor => (long)file.AccessorCount(accessor));

    // Results come in the order of the items, however the work finishes.
    private static IEnumerable<TResult> InOrder<TItem, TResult>(IEnumerable<TItem> items, Func<TItem, TResult> work, Func<TItem, long> vertices)
    {
        var running = new Queue<(Task<TResult> Task, long Vertices)>();
        long inFlight = 0;
        TResult Oldest()
        {
            var (task, weight) = running.Dequeue();
            inFlight -= weight;
            return task.GetAwaiter().GetResult();
        }
        try
        {
            foreach (TItem item in items)
            {
                long weight = vertices(item);
                while (running.Count > 0 && (running.Count >= MeshesAtOnce || inFlight + weight > VerticesAtOnce))
                    yield return Oldest();
                inFlight += weight;
                running.Enqueue((Task.Run(() => work(item)), weight));
            }
            while (running.Count > 0)
                yield return Oldest();
        }
        finally
        {
            // The glTF file must outlive every conversion still reading it.
            Task.WhenAll(running.Select(entry => entry.Task)).ContinueWith(_ => { }, TaskScheduler.Default).Wait();
        }
    }

    private static GltfMeshOptions WithMesh(GltfMeshOptions chosen, int mesh, int? skin, IReadOnlyCollection<string> allowedLosses) => new()
    {
        MeshIndex = mesh,
        SkinIndex = skin,
        AllowedLosses = allowedLosses,
        InfluenceTrim = chosen.InfluenceTrim,
        LeaveOutUnusedVertices = chosen.LeaveOutUnusedVertices,
        VertexColourProfile = chosen.VertexColourProfile,
    };
}
