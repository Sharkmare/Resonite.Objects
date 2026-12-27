using Resonite.Assets.Gltf;
using Resonite.Code.Catalogs;
using Resonite.Code.Checking;
using Resonite.Objects.AnimationLayers;
using Resonite.Objects.Avatars.BoneMapping;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Particles;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Uix;
using Resonite.Objects.Atlas;
using Resonite.Objects.Import.Fbx;

namespace Resonite.Objects.Cli;

public static class Program
{
    public const int Saved = 0;
    public const int FoundErrors = 1;
    public const int Misuse = 2;
    public const string CatalogVariable = "RESONITE_CODE_CATALOG";

    private const string Usage = $"""
        usage:
          resonite-objects save FILE.rcode --out OUT(.resonitepackage|.brson) --profile PROFILE.json
                                [--catalog CATALOG.json] [--object NAME]
          resonite-objects import-gltf FILE.glb --out OUT.resonitepackage --profile PROFILE.json
                                [--catalog CATALOG.json] [--leave FINDING[,FINDING]] [--leave-out PART[,PART]]
                                [--allow-animation-loss LOSS[,LOSS]] [--allow-mesh-loss LOSS[,LOSS]] [--allow-light-loss LOSS[,LOSS]] [--allow-node-loss LOSS[,LOSS]] [--normalize-light-intensity] [--mesh-encoding lz4|lzma] [--subdivide-linear-rotations]
                                [--materials OVERRIDES.json] [--uncompressed-textures] [--text OUT.rcode]
          resonite-objects read FILE(.resonitepackage|.brson) [--catalog CATALOG.json] [--out OUT.rcode] [--discard-graph-layout]
          resonite-objects layers SPEC.json --out OUT.resonitepackage --profile PROFILE.json
                                [--catalog CATALOG.json] [--text OUT.rcode]
          resonite-objects import-fbx FILE.fbx --out OUT.resonitepackage --profile PROFILE.json
                                [--catalog CATALOG.json] [--leave-out PART[,PART]] [--allow-mesh-loss LOSS[,LOSS]]
                                [--allow-animation-loss LOSS[,LOSS]] [--text OUT.rcode]
          resonite-objects atlas FILE(.png|.gif|.webp) --out OUT.resonitepackage --profile PROFILE.json
                                [--catalog CATALOG.json] [--form world|ui] [--timing always|clip] [--height N] [--name NAME] [--text OUT.rcode]
          resonite-objects ui SPEC.json --out OUT(.resonitepackage|.brson) --profile PROFILE.json
                                [--catalog CATALOG.json] [--text OUT.rcode]
          resonite-objects uix-vocabulary --out FILE.json
          resonite-objects map-bones SKELETON.json [SKELETON.json ...] [--out FILE | --out-dir DIR]
                                [--evidence both|names|structure] [--proportions FILE.json] [--trace]
        {FingerCommands.Usage}
          resonite-objects particles PRESET --out OUT(.resonitepackage|.brson) --profile PROFILE.json
                                [--catalog CATALOG.json] [--text OUT.rcode]
          resonite-objects particles --list

        save   checks the file and saves its object (or the one --object names) as a ResonitePackage or a
               BRSON record. PROFILE.json is the engine version and feature flags the record is written for;
               the catalog is --catalog or the file RESONITE_CODE_CATALOG names. Exit 0: saved; 1: the file
               has errors or holds what version 1 cannot save; 2: misuse.
        import-gltf  writes the default scene of a static glTF file as a ResonitePackage: its node tree, every mesh
               and image, and materials, textures and renderers that hold what the file's author wrote. --leave names
               import findings to write as if the file said nothing about them, which is also how a refused material
               is accepted with that part left out. --leave-out writes the scene without its cameras, which are refused
               otherwise, without its lights, or without the images no material samples (unsampled-images). KHR_lights_punctual lights are Light components; --allow-light-loss accepts
               what a Light cannot hold (light-photometric-intensity, light-intensity-clamped, light-range-infinite,
               light-range-node-scale, spot-inner-cone); --normalize-light-intensity divides every light by the brightest
               when it is above 1, as the engine's own model import does. --allow-node-loss node-matrix-shear writes a node whose matrix
               shears by more than float rounding without the shear, and reports the largest error. --mesh-encoding lzma writes every
               MeshX LZMA compressed instead of LZ4: smaller, lossless, slower to load. Its animations are AnimX assets played by one Animator; --allow-animation-loss accepts the losses of
               Resonite.Assets' converter (rotation-linear-nlerp, animation-pointer-channels, channels-without-node), and
               --allow-mesh-loss those of its mesh converter (uv-flip-rounding, custom-attributes and the others it names when it
               refuses). --subdivide-linear-rotations adds slerp keys inside linear rotation segments so they
               play as the file says instead of refusing rotation-linear-nlerp. --materials writes the material component each
               override names for its glTF material, checked against the catalog. --uncompressed-textures marks every imported texture Uncompressed, keeping
               what the file holds on the GPU instead of the engine's block compression. --text writes the object
               as Resonite Code too. Exit 0: written; 1: refused or does not check; 2: misuse.
        read   writes a saved object record as Resonite Code (to --out, or to the output), after saving the text
               again with the record's own header and finding it the same record but for ids. Exit 0: read; 1: the
               record holds what the text cannot say, or the text does not save back the same; 2: misuse.
        layers writes a layered animation object: a rig, a base clip and override layers with
               masks and weights, each clip an AnimX asset of the package. SPEC.json names the bones and the
               clips (paths relative to it). --text writes the object as Resonite Code too. Exit 0: written;
               1: the stack is refused or does not check; 2: misuse.
        ui     writes a UIX canvas from a spec in the vocabulary of our internal EX0Link mod's buildUIX, each
               element made as UIBuilder makes it. An unknown key, prop or style key, or one not written yet, is
               refused by name. --text writes the object as Resonite Code too. Exit 0: written; 1: the spec is
               refused or does not check; 2: misuse.
        uix-vocabulary  writes the names a UI spec may use (types, props per type, style keys, value types, colours) as
               JSON, for tools that complete or check a spec. Exit 0: written; 2: misuse.
        map-bones  maps each skeleton onto the BipedRig bones from its structure and its names, and writes
               the mapping as JSON with a confidence and the evidence for every bone: to --out (one
               skeleton), into --out-dir as NAME.mapping.json, or to the output. --evidence limits what is
               weighed, to measure each kind; --proportions replaces the body proportions the structure
               costs use (BodyProportions JSON). Exit 0: every skeleton is a biped; 1: one is not; 2: misuse.
        {FingerCommands.Help}
        particles  writes a preset particle effect (--list names them) as a ResonitePackage, or as a BRSON
               record when it uses no image. --text writes the object as Resonite Code too. Exit 0: written;
               1: refused by a particle rule or does not check; 2: misuse.
        """;

    public static int Main(string[] arguments) => Run(arguments, Console.Out, Console.Error);

    public static int Run(string[] arguments, TextWriter output, TextWriter errors)
    {
        if (arguments.Length == 0 || arguments[0] is "-h" or "--help")
        {
            (arguments.Length == 0 ? errors : output).WriteLine(Usage);
            return arguments.Length == 0 ? Misuse : Saved;
        }

        try
        {
            return arguments[0] switch
            {
                "save" => RunSave(arguments[1..], output),
                "import-gltf" => RunImportGltf(arguments[1..], output),
                "read" => RunRead(arguments[1..], output),
                "layers" => RunLayers(arguments[1..], output),
                "ui" => RunUi(arguments[1..], output),
                "atlas" => RunAtlas(arguments[1..], output),
                "import-fbx" => RunImportFbx(arguments[1..], output),
                "uix-vocabulary" => RunUixVocabulary(arguments[1..], output),
                "map-bones" => RunMapBones(arguments[1..], output),
                "finger-curls" => FingerCommands.RunFingerCurls(arguments[1..], output),
                "finger-crossings" => FingerCommands.RunFingerCrossings(arguments[1..], output),
                "particles" => RunParticles(arguments[1..], output),
                _ => throw new UsageException($"unknown command {arguments[0]}"),
            };
        }
        catch (UsageException exception)
        {
            errors.WriteLine($"resonite-objects: {exception.Message}");
            errors.WriteLine(Usage);
            return Misuse;
        }
        catch (Exception exception) when (exception is ObjectSaveException or GltfPackageException or GltfMaterialOverrideException or RecordReadException or LayerStackException or UixSpecException or ParticleEffectException)
        {
            errors.WriteLine($"resonite-objects: {exception.Message}");
            return FoundErrors;
        }
        catch (Exception exception) when (exception is CatalogException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException
            or FormatException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException or InvalidDataException or NotSupportedException)
        {
            errors.WriteLine($"resonite-objects: {exception.Message}");
            return Misuse;
        }
    }

    private static int RunSave(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, objectName = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--object": objectName = Value(arguments, ref index); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("save takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("save needs a file, --out and --profile");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");
        try
        {
            ObjectSaver.FormatFor(outPath);
        }
        catch (ObjectSaveException exception)
        {
            throw new UsageException(exception.Message);
        }

        var catalog = Catalog.Load(catalogPath);
        var profile = SaveProfile.Load(profilePath);
        var text = new System.Text.UTF8Encoding(false, true).GetString(File.ReadAllBytes(source));
        var outcome = ObjectSaver.Build(text, catalog, profile, objectName);
        foreach (var finding in outcome.Check.Findings)
            output.WriteLine($"{source}:{finding}");
        if (outcome.Tree is null)
            return FoundErrors;

        var name = objectName ?? outcome.Check.Objects[0].Declaration.Name;
        ObjectSaver.Write(outcome.Tree, name, outPath);
        output.WriteLine($"saved {name} to {outPath}");
        return Saved;
    }

    private static int RunImportGltf(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, textPath = null;
        var leave = new HashSet<string>(StringComparer.Ordinal);
        var leaveOut = new HashSet<string>(StringComparer.Ordinal);
        var animationLosses = new HashSet<string>(StringComparer.Ordinal);
        var meshLosses = new HashSet<string>(StringComparer.Ordinal);
        var lightLosses = new HashSet<string>(StringComparer.Ordinal);
        var nodeLosses = new HashSet<string>(StringComparer.Ordinal);
        bool uncompressedTextures = false, subdivideLinearRotations = false, normalizeLightIntensity = false;
        var meshEncoding = Resonite.Assets.Compression.AssetEncoding.Lz4;
        string? materialOverridesPath = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--text": textPath = Value(arguments, ref index); break;
                case "--leave": leave.UnionWith(Names(arguments, ref index)); break;
                case "--uncompressed-textures": uncompressedTextures = true; break;
                case "--subdivide-linear-rotations": subdivideLinearRotations = true; break;
                case "--normalize-light-intensity": normalizeLightIntensity = true; break;
                case "--mesh-encoding":
                    meshEncoding = Value(arguments, ref index) switch
                    {
                        "lz4" => Resonite.Assets.Compression.AssetEncoding.Lz4,
                        "lzma" => Resonite.Assets.Compression.AssetEncoding.Lzma,
                        var other => throw new UsageException($"--mesh-encoding is lz4 or lzma, not {other}"),
                    };
                    break;
                case "--materials": materialOverridesPath = Value(arguments, ref index); break;
                case "--leave-out": leaveOut.UnionWith(Names(arguments, ref index)); break;
                case "--allow-animation-loss": animationLosses.UnionWith(Names(arguments, ref index)); break;
                case "--allow-mesh-loss": meshLosses.UnionWith(Names(arguments, ref index)); break;
                case "--allow-light-loss": lightLosses.UnionWith(Names(arguments, ref index)); break;
                case "--allow-node-loss": nodeLosses.UnionWith(Names(arguments, ref index)); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("import-gltf takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("import-gltf needs a file, --out and --profile");
        if (ObjectSaver.FormatFor(outPath) != SaveFormat.Package)
            throw new UsageException("import-gltf writes a .resonitepackage, which carries the meshes and images");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");

        var options = new GltfPackageOptions { LeaveAtEngineDefault = leave, LeaveOut = leaveOut, AnimationLosses = animationLosses, LightLosses = lightLosses, NodeLosses = nodeLosses, NormalizeLightIntensity = normalizeLightIntensity, MeshEncoding = meshEncoding, Mesh = new GltfMeshOptions { AllowedLosses = meshLosses }, UncompressedTextures = uncompressedTextures, SubdivideLinearRotations = subdivideLinearRotations,
            MaterialOverrides = materialOverridesPath is null ? new Dictionary<int, GltfMaterialOverride>() : GltfMaterialOverrides.Read(materialOverridesPath) };
        var result = GltfPackageWriter.Write(source, outPath, Catalog.Load(catalogPath), SaveProfile.Load(profilePath), options);
        foreach (var warning in result.Warnings)
            output.WriteLine($"{source}: warning: {warning}");
        if (textPath is not null)
            File.WriteAllText(textPath, result.Text);
        output.WriteLine($"wrote {outPath}");
        return Saved;
    }

    private static int RunImportFbx(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, textPath = null;
        var leaveOut = new HashSet<string>(StringComparer.Ordinal);
        var meshLosses = new HashSet<string>(StringComparer.Ordinal);
        var animationLosses = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--text": textPath = Value(arguments, ref index); break;
                case "--leave-out": leaveOut.UnionWith(Names(arguments, ref index)); break;
                case "--allow-mesh-loss": meshLosses.UnionWith(Names(arguments, ref index)); break;
                case "--allow-animation-loss": animationLosses.UnionWith(Names(arguments, ref index)); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("import-fbx takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("import-fbx needs a file, --out and --profile");
        if (ObjectSaver.FormatFor(outPath) != SaveFormat.Package)
            throw new UsageException("import-fbx writes a .resonitepackage, which carries the meshes");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");

        FbxPackageResult result;
        try
        {
            result = FbxPackageWriter.Write(source, outPath, Catalog.Load(catalogPath), SaveProfile.Load(profilePath),
                new FbxPackageOptions { LeaveOut = leaveOut, MeshLosses = meshLosses, AnimationLosses = animationLosses });
        }
        catch (FbxPackageException refusal)
        {
            output.WriteLine($"resonite-objects: {refusal.Message}");
            return FoundErrors;
        }
        foreach (string warning in result.Warnings)
            output.WriteLine($"{source}: warning: {warning}");
        if (textPath is not null)
            File.WriteAllText(textPath, result.Text);
        output.WriteLine($"wrote {outPath}");
        return Saved;
    }

    private static int RunAtlas(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, textPath = null, name = null;
        var form = AtlasForm.World;
        var timing = AtlasTiming.Always;
        float height = 1f;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--text": textPath = Value(arguments, ref index); break;
                case "--name": name = Value(arguments, ref index); break;
                case "--form": form = Enum.TryParse(Value(arguments, ref index), ignoreCase: true, out AtlasForm parsedForm) ? parsedForm : throw new UsageException("--form is world or ui"); break;
                case "--timing": timing = Enum.TryParse(Value(arguments, ref index), ignoreCase: true, out AtlasTiming parsedTiming) ? parsedTiming : throw new UsageException("--timing is always or clip"); break;
                case "--height": height = float.TryParse(Value(arguments, ref index), System.Globalization.CultureInfo.InvariantCulture, out float parsedHeight) ? parsedHeight : throw new UsageException("--height is a number"); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("atlas takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("atlas needs a file, --out and --profile");
        if (ObjectSaver.FormatFor(outPath) != SaveFormat.Package)
            throw new UsageException("atlas writes a .resonitepackage, which carries the texture");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");

        var options = new AtlasObjectOptions { Form = form, Timing = timing, Height = height, ObjectName = name };
        AtlasObjectResult result;
        try
        {
            result = AtlasObjectWriter.Write(source, outPath, Catalog.Load(catalogPath), SaveProfile.Load(profilePath), options);
        }
        catch (AtlasObjectException refusal)
        {
            output.WriteLine($"resonite-objects: {refusal.Message}");
            return FoundErrors;
        }
        if (textPath is not null)
            File.WriteAllText(textPath, result.Text);
        output.WriteLine($"wrote {outPath}: {result.Atlas.FrameCount} frames in a {result.Atlas.Columns} by {result.Atlas.Rows} grid, {result.Atlas.Timing.Total}");
        return Saved;
    }

    private static int RunLayers(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, textPath = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--text": textPath = Value(arguments, ref index); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("layers takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("layers needs a file, --out and --profile");
        if (ObjectSaver.FormatFor(outPath) != SaveFormat.Package)
            throw new UsageException("layers writes a .resonitepackage, which carries the clips");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");

        var result = LayerStackPackageWriter.Write(LayerStackSpec.Read(source), outPath, Catalog.Load(catalogPath), SaveProfile.Load(profilePath));
        if (textPath is not null)
            File.WriteAllText(textPath, result.Text);
        output.WriteLine($"wrote {outPath}");
        return Saved;
    }

    private static int RunUi(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, profilePath = null, catalogPath = null, textPath = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--text": textPath = Value(arguments, ref index); break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("ui takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null || outPath is null || profilePath is null)
            throw new UsageException("ui needs a file, --out and --profile");
        ObjectSaver.FormatFor(outPath);
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");

        var result = UixObjectWriter.Write(UixSpec.Read(source), outPath, Catalog.Load(catalogPath), SaveProfile.Load(profilePath));
        if (textPath is not null)
            File.WriteAllText(textPath, result.Text);
        output.WriteLine($"wrote {outPath}");
        return Saved;
    }

    private static int RunUixVocabulary(string[] arguments, TextWriter output)
    {
        string? outPath = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                default: throw new UsageException($"unknown argument {arguments[index]}");
            }
        }

        if (outPath is null)
            throw new UsageException("uix-vocabulary needs --out");
        File.WriteAllText(outPath, UixVocabulary.Text(), new System.Text.UTF8Encoding(false));
        output.WriteLine($"wrote {outPath}");
        return Saved;
    }

    private static int RunRead(string[] arguments, TextWriter output)
    {
        string? source = null, outPath = null, catalogPath = null;
        bool discardGraphLayout = false;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case RecordEquality.DiscardGraphLayout: discardGraphLayout = true; break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (source is not null)
                        throw new UsageException("read takes one file");
                    source = arguments[index];
                    break;
            }
        }

        if (source is null)
            throw new UsageException("read needs a file");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");
        Resonite.Assets.DataTrees.DataTreeDictionary record;
        try
        {
            record = ObjectSaver.FormatFor(source) == SaveFormat.Package
                ? ReadPackage(source)
                : Resonite.Assets.DataTrees.DataTreeFile.Read(source);
        }
        catch (ObjectSaveException exception)
        {
            throw new UsageException(exception.Message);
        }

        var readBack = RecordEquality.ReadAndSaveAgain(record, Catalog.Load(catalogPath), discardGraphLayout);
        if (readBack.Differences.Count > 0)
        {
            foreach (string difference in readBack.Differences)
                output.WriteLine($"{source}: saved again, {difference}");
            return FoundErrors;
        }

        if (readBack.NodesLaidOutAnew > 0)
            Console.Error.WriteLine($"{source}: {readBack.NodesLaidOutAnew} graph nodes are laid out anew");

        if (outPath is null)
            output.Write(readBack.Text);
        else
            File.WriteAllText(outPath, readBack.Text);
        return Saved;
    }

    private static int RunParticles(string[] arguments, TextWriter output)
    {
        string? preset = null, outPath = null, profilePath = null, catalogPath = null, textPath = null;
        bool list = false;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--profile": profilePath = Value(arguments, ref index); break;
                case "--catalog": catalogPath = Value(arguments, ref index); break;
                case "--text": textPath = Value(arguments, ref index); break;
                case "--list": list = true; break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    if (preset is not null)
                        throw new UsageException("particles takes one preset");
                    preset = arguments[index];
                    break;
            }
        }

        if (list)
        {
            foreach (string name in ParticlePresets.All.Keys)
                output.WriteLine(name);
            return Saved;
        }
        if (preset is null || outPath is null || profilePath is null)
            throw new UsageException("particles needs a preset, --out and --profile");
        if (!ParticlePresets.All.TryGetValue(preset, out var make))
            throw new UsageException($"no preset {preset}; the presets are {string.Join(", ", ParticlePresets.All.Keys)}");
        catalogPath ??= Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrEmpty(catalogPath))
            throw new UsageException($"no catalog: pass --catalog or set {CatalogVariable}");
        try
        {
            ObjectSaver.FormatFor(outPath);
        }
        catch (ObjectSaveException exception)
        {
            throw new UsageException(exception.Message);
        }

        var result = ParticleEffectWriter.Write(make(), outPath, Catalog.Load(catalogPath), SaveProfile.Load(profilePath));
        foreach (var warning in result.Warnings)
            output.WriteLine($"{preset}: warning: {warning}");
        if (textPath is not null)
            File.WriteAllText(textPath, result.Text);
        output.WriteLine($"wrote {outPath}");
        return Saved;
    }

    private static Resonite.Assets.DataTrees.DataTreeDictionary ReadPackage(string path)
    {
        using var package = Resonite.Assets.Packages.ResonitePackage.Open(path);
        return package.ReadMainTree();
    }

    private static int RunMapBones(string[] arguments, TextWriter output)
    {
        var sources = new List<string>();
        string? outPath = null, outDirectory = null;
        var evidence = BoneEvidence.Both;
        BodyProportions? proportions = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--out": outPath = Value(arguments, ref index); break;
                case "--out-dir": outDirectory = Value(arguments, ref index); break;
                case "--proportions": proportions = BoneMappingJson.ReadProportions(File.ReadAllText(Value(arguments, ref index))); break;
                case "--trace": BipedMapper.Trace = line => Console.Error.WriteLine(line); break;
                case "--evidence":
                    evidence = Value(arguments, ref index) switch
                    {
                        "both" => BoneEvidence.Both,
                        "names" => BoneEvidence.Names,
                        "structure" => BoneEvidence.Structure,
                        var other => throw new UsageException($"--evidence takes both, names or structure, not {other}"),
                    };
                    break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new UsageException($"unknown option {option}");
                default:
                    sources.Add(arguments[index]);
                    break;
            }
        }
        if (sources.Count == 0)
            throw new UsageException("map-bones needs a skeleton file");
        if (outPath is not null && (sources.Count > 1 || outDirectory is not null))
            throw new UsageException("--out takes one skeleton; use --out-dir for several");

        bool allBiped = true;
        foreach (string source in sources)
        {
            BipedMapping mapping = BipedMapper.Map(BoneMappingJson.ReadSkeleton(File.ReadAllText(source)), evidence, proportions);
            allBiped &= mapping.IsBiped;
            string json = BoneMappingJson.WriteMapping(mapping);
            if (outDirectory is not null)
            {
                Directory.CreateDirectory(outDirectory);
                string stem = Path.GetFileNameWithoutExtension(source);
                if (stem.EndsWith(".skeleton", StringComparison.OrdinalIgnoreCase))
                    stem = stem[..^".skeleton".Length];
                File.WriteAllText(Path.Combine(outDirectory, stem + ".mapping.json"), json);
            }
            else if (outPath is not null)
                File.WriteAllText(outPath, json);
            else
                output.WriteLine(json);
        }
        return allBiped ? Saved : FoundErrors;
    }

    private static string[] Names(string[] arguments, ref int index) =>
        Value(arguments, ref index).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string Value(string[] arguments, ref int index)
    {
        if (index + 1 >= arguments.Length)
            throw new UsageException($"{arguments[index]} takes a value");
        return arguments[++index];
    }

    internal sealed class UsageException(string message) : Exception(message);
}
