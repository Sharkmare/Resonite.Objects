#if ENGINE
#nullable disable
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using Renderite.Shared;

namespace Resonite.Objects.EngineTests;

/// <summary>FrooxEngine's own World, slots and components in the test process, with no Engine.Initialize: no renderer,
/// cloud session, audio device or network. Engine.Initialize would bring all of those up, so the engine object is made
/// uninitialized and given, one member at a time, what a World and Slot.LoadObject dereference (the members set in
/// <see cref="Boot"/>). The data model itself is initialized as Engine.Initialize initializes it. World time advances
/// at a fixed step, so what reads WorldTime is deterministic.</summary>
internal sealed class OfflineEngine
{
    private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const double FrameSeconds = 1.0 / 60.0;
    private static readonly TimeSpan FrameSpan = TimeSpan.FromTicks((long)Math.Round(FrameSeconds * TimeSpan.TicksPerSecond));
    private static readonly string[] SwallowedExceptionMarkers = { "Exception when Updating object", "Exception when running Startup on object" };

    private static readonly FieldInfo TimeStopwatchField = typeof(TimeController).GetField("_update", AnyMember);
    private static readonly FieldInfo TimeLastElapsedField = typeof(TimeController).GetField("_lastElapsed", AnyMember);
    private static readonly MethodInfo PhysicsSyncMethod = typeof(PhysicsManager).GetMethod("Sync", AnyMember);

    private readonly ConcurrentQueue<string> _swallowedExceptions = new();

    public Engine Engine { get; private set; }
    public World World { get; private set; }

    /// <summary>Every URL the engine tried to fetch. A load that needs nothing outside the package leaves it empty.</summary>
    public ConcurrentQueue<string> RefusedDownloads { get; } = new();

    /// <summary>The engine catches what a component throws in its startup or update, logs it and carries on, so a broken
    /// object shows up only as log text. These are those reports.</summary>
    public IReadOnlyCollection<string> SwallowedExceptions => _swallowedExceptions;

    public static OfflineEngine Start(string workDirectory)
    {
        var offline = new OfflineEngine();
        offline.Boot(workDirectory);
        return offline;
    }

    private void Boot(string workDirectory)
    {
        UniLog.OnLog += RecordSwallowedException;
        UniLog.OnError += RecordSwallowedException;
        // EngineInitializer scans the current directory for the ProtoFlux node assemblies
        Environment.CurrentDirectory = EngineAssemblies.EngineDirectory;

        Engine = Uninitialized<Engine>();
        SetMember(typeof(Engine), "Current", Engine);
        var manager = Uninitialized<WorldManager>();
        SetMember(manager, "Engine", Engine);
        SetMember(Engine, "WorldManager", manager);

        // AudioManager's constructor adds a space to the simulator and AudioOutput reads the group volumes: a real
        // simulator, no device. An uninitialized object skips field initializers, so the tables are set here.
        var audio = Uninitialized<AudioSystem>();
        SetMember(audio, "Simulator", new Awwdio.AudioSimulator(48000));
        Type groupType = typeof(AudioSystem).GetMethod("GetAudioTypeGroupVolume").GetParameters()[0].ParameterType;
        SetMember(audio, "computedGroupVolumes", Enumerable.Repeat(1f, Enum.GetValues(groupType).Length).ToArray());
        SetMember(audio, "categoryVolumes", new ConcurrentDictionary<string, float>());
        SetMember(audio, "AudioInputs", new List<AudioInput>());
        SetMember(audio, "_defaultAudioInputIndex", -1);
        SetMember(Engine, "AudioSystem", audio);
        SetMember(Engine, "RenderSystem", Uninitialized<RenderSystem>());   // HasRenderer false: render managers are skipped
        SetMember(Engine, "SystemInfo", new StandaloneSystemInfo());
        SetMember(Engine, "ProcessorCount", Environment.ProcessorCount);
        SetMember(Engine, "PerfStats", new PerformanceStats(Engine));
        SetMember(Engine, "WorkProcessor", new WorkProcessor());
        SetMember(Engine, "GlobalCoroutineManager", new CoroutineManager(Engine, null));
        SetMember(Engine, "Cloud", SignedOutCloud());
        SetMember(Engine, "PlatformProfile", Engine.Cloud.Platform);
        SetMember(Engine, "InputInterface", new InputInterface(Engine, HeadOutputDevice.Headless));
        // AppPath roots only the type registry's metadata cache
        SetMember(Engine, "AppPath", workDirectory);

        EngineInitializer.InitializeFrooxEngine(Engine, new LaunchOptions()).GetAwaiter().GetResult();
        InitializeLocalStorage(workDirectory);
        World = CreateLocalWorld(manager);
        Frame();
    }

    /// <summary>The cloud interface signed in to nothing. Slot.LoadObject rewrites asset URLs through Platform and
    /// Assets; WorldConfiguration and User read the session and status every update; every HTTP client is answered by
    /// a handler that records the URL and refuses.</summary>
    private EngineSkyFrostInterface SignedOutCloud()
    {
        var cloud = Uninitialized<EngineSkyFrostInterface>();
        SetMember(cloud, "Apps", Uninitialized<SkyFrost.Base.AppsManager>());
        SetMember(cloud, "Platform", SkyFrost.Base.SkyFrostConfig.DEFAULT_PRODUCTION.Platform);
        var assets = Uninitialized<SkyFrost.Base.CloudflareAssetInterface>();
        assets.Initialize(cloud);
        SetMember(cloud, "Assets", assets);
        var session = Uninitialized<SkyFrost.Base.SessionManager>();
        SetMember(session, "Cloud", cloud);
        SetMember(cloud, "Session", session);
        SetMember(cloud, "Status", Uninitialized<SkyFrost.Base.UserStatusManager>());
        SetMember(cloud, "Api", new SkyFrost.Base.ApiClient(new HttpClient(new RefusingHandler(RefusedDownloads)), null, null));
        SetMember(cloud, "SafeHttpClient", new HttpClient(new RefusingHandler(RefusedDownloads)));
        return cloud;
    }

    /// <summary>A LocalDB and AssetManager built by their own constructors and Initialize, as Engine.Initialize builds
    /// them, in a directory of the test run.</summary>
    private void InitializeLocalStorage(string workDirectory)
    {
        string root = Path.Combine(workDirectory, "LocalDB");
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
        string permanent = Path.Combine(root, "Data");
        string temporary = Path.Combine(root, "Cache");
        Directory.CreateDirectory(permanent);
        Directory.CreateDirectory(temporary);
        var localDB = new LocalDB(null, permanent, temporary, new HashSet<string>());
        localDB.Initialize(null).GetAwaiter().GetResult();
        localDB.AssignCloud(Engine.Cloud);
        Elements.Assets.AssetVariantHelper.TempFolder = localDB.AssetCachePath;
        SetMember(Engine, "LocalDB", localDB);
        var assetManager = new AssetManager();
        ((Task)Call(assetManager, "Initialize", Engine)).GetAwaiter().GetResult();
        SetMember(Engine, "AssetManager", assetManager);
    }

    /// <summary>The steps of World.LocalWorld except CreateHostUser and StartRunning, which read the cloud session,
    /// the machine id and the moderation hooks: a host user with fixed identity values, in a running, focused world.</summary>
    private World CreateLocalWorld(WorldManager manager)
    {
        ConstructorInfo constructor = typeof(World).GetConstructors(AnyMember).First(candidate => candidate.GetParameters().Length == 3);
        var world = (World)constructor.Invoke(new object[] { manager, true, false });
        Call(world.Types, "InitializeAssemblies", GlobalTypeRegistry.CoreAssemblies);
        Call(world, "InitializeRandomization", 0, null, null);
        var user = (User)Call(world, "InternalCreateUser");
        Call(world, "SetLocalUser", user);
        SetMember(user, "InitializingEnabled", true);
        user.UserName = "Engine Tests";
        user.UserID = "U-EngineTests";
        user.MachineID = "engine-tests";
        user.AllocationIDStart = 1uL;
        user.AllocationID = 0;
        user.Platform = Engine.Platform;
        // World.ShouldRunFullUpdateCycle skips the ProtoFlux update stage of a one-user Headless world
        user.HeadDevice = HeadOutputDevice.Screen;
        SetMember(user, "InitializingEnabled", false);
        SetMember(world, "State", World.WorldState.Running);
        SetMember(world, "InitState", World.InitializationState.Finished);
        world.Focus = World.WorldFocus.Focused;
        SetMember(manager, "worlds", new List<World> { world });
        SetMember(manager, "FocusedWorld", world);
        // TimeController takes each frame's delta from this stopwatch: stopped, a frame advances exactly FrameSpan
        ((Stopwatch)TimeStopwatchField.GetValue(world.Time)).Stop();
        return world;
    }

    /// <summary>One engine frame: the global coroutine queue, then the world's refresh, in the order of the engine's
    /// GlobalCoroutinesUpdate and WorldUpdate stages, then the physics refit the next refresh would wait for.</summary>
    public void Frame()
    {
        Engine.GlobalCoroutineManager.ExecuteWorldQueue(FrameSpan.TotalSeconds);
        var stopwatch = (Stopwatch)TimeStopwatchField.GetValue(World.Time);
        TimeLastElapsedField.SetValue(World.Time, stopwatch.Elapsed - FrameSpan);
        World.Refresh();
        PhysicsSyncMethod.Invoke(World.Physics, null);
    }

    public void Frames(int count)
    {
        for (int frame = 0; frame < count; frame++)
            Frame();
    }

    /// <summary>A change made between frames, under the data-model lock the world thread takes between refreshes.</summary>
    public void Modify(Action change)
    {
        if (World.ConnectorManager.Lock == ConnectorManager.LockOwner.None)
            World.ConnectorManager.DataModelLock(Thread.CurrentThread);
        change();
    }

    /// <summary>A saved package loaded as Slot.LoadObject loads one: the package decoded, the main record's data tree
    /// read, and the object loaded onto a new slot under the world root, which becomes the object's root.</summary>
    public Slot LoadPackage(string path)
    {
        using var package = Elements.Assets.RecordPackage.Decode(path);
        var record = package.MainRecord ?? throw new InvalidDataException($"{path} has no main record");
        string signature = Elements.Assets.RecordPackage.GetAssetSignature(new Uri(record.AssetURI));
        DataTreeDictionary tree;
        using (System.IO.Stream stream = package.ReadAsset(signature))
            tree = DataTreeConverter.LoadAuto(stream) ?? throw new InvalidDataException($"{path}: the main record's asset did not load");
        Slot slot = null;
        Modify(() =>
        {
            slot = World.RootSlot.AddSlot(record.Name);
            slot.LoadObject(tree, record);
        });
        return slot;
    }

    /// <summary>A package imported as PackageImporter.ImportPackage imports one: every packdb asset the record names is
    /// moved into the local database and its URL rewritten to the local one, so the engine loads the asset the package
    /// holds, then the object is loaded onto a new slot. LoadPackage leaves the URLs as they are.</summary>
    public Slot ImportPackage(string path)
    {
        using var package = Elements.Assets.RecordPackage.Decode(path);
        var record = package.MainRecord ?? throw new InvalidDataException($"{path} has no main record");
        string signature = Elements.Assets.RecordPackage.GetAssetSignature(new Uri(record.AssetURI));
        DataTreeDictionary tree;
        using (System.IO.Stream stream = package.ReadAsset(signature))
            tree = DataTreeConverter.LoadAuto(stream) ?? throw new InvalidDataException($"{path}: the main record's asset did not load");
        var graph = new SavedGraph(tree);
        var imported = new Dictionary<Uri, Uri>();
        foreach (DataTreeValue urlNode in graph.URLNodes)
        {
            if (urlNode.IsNull || urlNode.TryExtractURL() is not { Scheme: "packdb" } url)
                continue;
            if (!imported.TryGetValue(url, out Uri local))
            {
                string assetSignature = Elements.Assets.RecordPackage.GetAssetSignature(url);
                string file = Engine.LocalDB.GetTempFilePath();
                using (FileStream stream = File.OpenWrite(file))
                    package.ExtractAsset(assetSignature, stream);
                local = Engine.LocalDB.ImportLocalAssetAsync(file, LocalDB.ImportLocation.Move, null, assetSignature).GetAwaiter().GetResult();
                imported.Add(url, local);
            }
            urlNode.UpdateValue(local);
        }
        Slot slot = null;
        Modify(() =>
        {
            slot = World.RootSlot.AddSlot(record.Name);
            slot.LoadObject(graph.Root, record);
        });
        return slot;
    }

    /// <summary>Runs frames until the condition holds, sleeping between them so the engine's background asset loads
    /// can finish; false when it still does not hold after the timeout.</summary>
    public bool FramesUntil(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > timeout)
                return false;
            Frame();
            Thread.Sleep(5);
        }
        return true;
    }

    public void Remove(Slot slot) => Modify(slot.Destroy);

    private void RecordSwallowedException(string message)
    {
        if (SwallowedExceptionMarkers.Any(message.Contains))
            _swallowedExceptions.Enqueue(message);
    }

    private static T Uninitialized<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static object Call(object target, string method, params object[] arguments)
    {
        Type type = target as Type ?? target.GetType();
        MethodInfo info = type.GetMethods(AnyMember).First(candidate => candidate.Name == method && candidate.GetParameters().Length == arguments.Length);
        return info.Invoke(target is Type ? null : target, arguments);
    }

    /// <summary>Sets a member through its backing field or a field of that name, then reads a property of that name back
    /// and throws when the value did not take: a write that silently misses would leave a shim unset.</summary>
    private static void SetMember(object target, string name, object value)
    {
        Type type = target as Type ?? target.GetType();
        object instance = target is Type ? null : target;
        FieldInfo field = null;
        for (Type current = type; current != null && field == null; current = current.BaseType)
            field = current.GetField($"<{name}>k__BackingField", AnyMember) ?? current.GetField(name, AnyMember);
        if (field == null)
            throw new MissingMemberException(type.FullName, name);
        field.SetValue(instance, value);
        PropertyInfo property = type.GetProperty(name, AnyMember);
        if (property?.GetMethod != null && !Equals(property.GetValue(instance), value))
            throw new InvalidOperationException($"{type.Name}.{name} did not take the value {value}");
    }

    private sealed class RefusingHandler(ConcurrentQueue<string> refused) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            refused.Enqueue(request.RequestUri?.ToString() ?? "?");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        }
    }
}

/// <summary>The engine's assemblies, and the native libraries they load, come from the install's Headless folder at
/// run time. The resolvers are installed when this test assembly loads, before any engine type is touched.</summary>
internal static class EngineAssemblies
{
    public static string EngineDirectory { get; } = Environment.GetEnvironmentVariable("RESONITE_ENGINE_DIR")
        ?? typeof(EngineAssemblies).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "EngineDir").Value;

    [ModuleInitializer]
    internal static void InstallResolvers()
    {
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string candidate = Path.Combine(EngineDirectory, name.Name + ".dll");
            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        };
        string[] nativeDirectories = { Path.Combine(EngineDirectory, "runtimes", "win-x64", "native"), EngineDirectory };
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
        {
            foreach (string directory in nativeDirectories)
                foreach (string candidate in new[] { Path.Combine(directory, name), Path.Combine(directory, name + ".dll") })
                    if (File.Exists(candidate))
                        return System.Runtime.InteropServices.NativeLibrary.Load(candidate);
            return IntPtr.Zero;
        };
    }
}
#endif
