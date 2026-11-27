using Polycode.NostalgicPlayer.Agent.ModuleConverter.ModuleConverter;
using Polycode.NostalgicPlayer.Agent.Player.FutureComposer;
using Polycode.NostalgicPlayer.Agent.Player.SoundMon;
using Polycode.NostalgicPlayer.Kit.Bases;
using Polycode.NostalgicPlayer.Kit.Containers;
using Polycode.NostalgicPlayer.Kit.Containers.Flags;
using Polycode.NostalgicPlayer.Kit.Interfaces;
using Polycode.NostalgicPlayer.Kit.Streams;
using Polycode.NostalgicPlayer.Kit.Utility.Interfaces;
using Polycode.NostalgicPlayer.Library.Agent;
using Polycode.NostalgicPlayer.Library.Application;
using Polycode.NostalgicPlayer.Library.Containers;
using Polycode.NostalgicPlayer.Library.Loaders;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Static, zero-reflection <see cref="IAgentManager"/> registering only the explicit strongly-typed
/// NostalgicPlayer agents bundled with MyCoolPlayer. Avoids scanning application DLL directories.
/// </summary>
internal sealed class StaticAgentManager : IAgentManager
{
    readonly object _lock = new();
    readonly Dictionary<AgentType, List<AgentInfo>> _agentsByType = [];
    readonly Dictionary<Guid, AgentInfo[]> _agentsById = [];
    readonly List<IVisualAgent> _visualAgents = [];

    /// <summary>Creates a static agent manager pre-populated with explicit NostalgicPlayer agent instances.</summary>
    /// <param name="agents">Strongly-typed agent instances to register.</param>
    public StaticAgentManager(params IAgent[] agents)
    {
        foreach (AgentType agentType in Enum.GetValues<AgentType>())
            _agentsByType[agentType] = [];

        foreach (IAgent agent in agents)
            RegisterAgent(agent);
    }

    /// <summary>Registers a strongly-typed NostalgicPlayer agent and indexes all of its supported formats.</summary>
    /// <param name="agent">Agent instance to register.</param>
    public void RegisterAgent(IAgent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);

        lock (_lock)
        {
            List<AgentInfo> entries = [];
            AgentSupportInfo[]? supportInfos = agent.AgentInformation;
            if (supportInfos is not null)
            {
                foreach (AgentSupportInfo info in supportInfos)
                {
                    IAgentWorker? worker = agent.CreateInstance(info.TypeId);
                    AgentType? agentType = ResolveAgentType(worker);
                    if (agentType.HasValue)
                    {
                        var agentInfo = new AgentInfo(
                            agent,
                            info.Name,
                            info.Description,
                            agent.Version,
                            info.TypeId,
                            worker is IAgentSettingsRegistrar,
                            worker is IAgentDisplay);

                        _agentsByType[agentType.Value].Add(agentInfo);
                        entries.Add(agentInfo);
                    }
                }
            }

            _agentsById[agent.AgentId] = [.. entries];
        }
    }

    /// <summary>No-op override preventing reflection scanning of application DLL folders.</summary>
    public void LoadAllAgents() { }

    /// <summary>No-op override preventing reflection scanning of application DLL folders.</summary>
    /// <param name="callback">Optional progress callback invoked once with static agent count.</param>
    public void LoadAllAgents(IAgentManager.LoadAgentProgressHandler callback)
    {
        int total = _agentsById.Count;
        callback?.Invoke(total, total);
    }

    /// <summary>Looks up a registered agent descriptor by category and format type GUID.</summary>
    /// <param name="agentType">Agent category.</param>
    /// <param name="typeId">Format type identifier.</param>
    /// <returns>Matching <see cref="AgentInfo"/> or null if not registered.</returns>
    public AgentInfo? GetAgent(AgentType agentType, Guid typeId)
    {
        lock (_lock)
        {
            return _agentsByType.TryGetValue(agentType, out List<AgentInfo>? list)
                ? list.FirstOrDefault(a => a.TypeId == typeId)
                : null;
        }
    }

    /// <summary>Returns a thread-safe snapshot of every registered agent format descriptor.</summary>
    /// <returns>All registered <see cref="AgentInfo"/> items.</returns>
    public IEnumerable<AgentInfo> GetAllAgents()
    {
        lock (_lock)
        {
            return _agentsByType.Values.SelectMany(static list => list).ToArray();
        }
    }

    /// <summary>Returns all registered agents belonging to the requested category.</summary>
    /// <param name="agentType">Agent category to query.</param>
    /// <returns>Array of matching <see cref="AgentInfo"/> items.</returns>
    public AgentInfo[] GetAllAgents(AgentType agentType)
    {
        lock (_lock)
        {
            return _agentsByType.TryGetValue(agentType, out List<AgentInfo>? list) ? [.. list] : [];
        }
    }

    /// <summary>Returns all format types provided by a specific agent assembly GUID.</summary>
    /// <param name="agentId">Agent GUID.</param>
    /// <returns>Array of registered types for that agent.</returns>
    public AgentInfo[] GetAllTypes(Guid agentId)
    {
        lock (_lock)
        {
            return _agentsById.TryGetValue(agentId, out AgentInfo[]? list) ? list : [];
        }
    }

    /// <summary>Returns null because static in-process agents do not use disk-based GUI settings pages.</summary>
    /// <param name="settingAgentId">Setting agent GUID.</param>
    /// <returns>Always null.</returns>
    public IAgentSettings? GetSettingAgent(Guid settingAgentId) => null;

    /// <summary>No-op because static agents are loaded permanently in-process.</summary>
    /// <param name="agentId">Agent GUID.</param>
    public void LoadAgent(Guid agentId) { }

    /// <summary>No-op because static agents remain resident in-process.</summary>
    /// <param name="agentId">Agent GUID.</param>
    public void UnloadAgent(Guid agentId) { }

    /// <summary>Registers a live visual telemetry agent to receive channel updates from active mixers.</summary>
    /// <param name="visualAgent">Visual agent instance to subscribe.</param>
    public void RegisterVisualAgent(IVisualAgent visualAgent)
    {
        if (visualAgent is null) return;
        lock (_lock)
        {
            if (!_visualAgents.Contains(visualAgent))
                _visualAgents.Add(visualAgent);
        }
    }

    /// <summary>Unregisters a visual telemetry agent so it no longer receives mixer callbacks.</summary>
    /// <param name="visualAgent">Visual agent instance to remove.</param>
    public void UnregisterVisualAgent(IVisualAgent visualAgent)
    {
        if (visualAgent is null) return;
        lock (_lock)
        {
            _visualAgents.Remove(visualAgent);
        }
    }

    /// <summary>Returns a thread-safe snapshot of all currently registered visual agents.</summary>
    /// <returns>Snapshot sequence of registered visual agents.</returns>
    public IEnumerable<IVisualAgent> GetRegisteredVisualAgent()
    {
        lock (_lock)
        {
            return _visualAgents.ToArray();
        }
    }

    static AgentType? ResolveAgentType(IAgentWorker? worker) => worker switch
    {
        IOutputAgent => AgentType.Output,
        IPlayerAgent => AgentType.Players,
        IStreamerAgent => AgentType.Streamers,
        ISampleLoaderAgent or ISampleSaverAgent => AgentType.SampleConverters,
        IModuleConverterAgent => AgentType.ModuleConverters,
        IVisualAgent => AgentType.Visuals,
        IFileDecruncherAgent => AgentType.FileDecrunchers,
        IArchiveDecruncherAgent => AgentType.ArchiveDecrunchers,
        _ => null
    };
}

/// <summary>
/// Pull-based RAM output agent capturing NostalgicPlayer's 48 kHz stereo 32-bit integer <see cref="SoundStream"/>
/// without opening audio hardware devices or writing temporary files.
/// </summary>
internal sealed class MemoryPullOutputAgent : OutputAgentBase
{
    readonly int _sampleRate;
    readonly int _bufferFrames;

    /// <summary>Creates a pull-based RAM output agent targeting the specified PCM output format.</summary>
    /// <param name="sampleRate">Target output sample rate in hertz (defaults to 48000 Hz).</param>
    /// <param name="bufferFrames">Maximum stereo frame chunk size per read call.</param>
    public MemoryPullOutputAgent(int sampleRate = AppConstants.MasterSampleRate, int bufferFrames = 4096)
    {
        _sampleRate = sampleRate > 0 ? sampleRate : AppConstants.MasterSampleRate;
        _bufferFrames = Math.Max(256, bufferFrames);
    }

    /// <summary>Currently bound pull-based <see cref="SoundStream"/>.</summary>
    public SoundStream? Stream { get; private set; }

    /// <summary>Declares flush support so the mixer cleanly drains buffers on seek or stop.</summary>
    public override OutputSupportFlag SupportFlags => OutputSupportFlag.FlushMe;

    /// <summary>No-op because <see cref="Polycode.NostalgicPlayer.Library.Players.IPlayer"/> manages <see cref="SoundStream.Start"/> directly before <see cref="SwitchStream"/>.</summary>
    public override void Play() { }

    /// <summary>No-op because <see cref="Polycode.NostalgicPlayer.Library.Players.IPlayer"/> manages <see cref="SoundStream.Stop"/> directly.</summary>
    public override void Stop() { }

    /// <summary>No-op because <see cref="Polycode.NostalgicPlayer.Library.Players.IPlayer"/> manages <see cref="SoundStream.Pause"/> directly.</summary>
    public override void Pause() { }

    /// <summary>No-op master volume hook because volume mixing is managed downstream by AudioEngine.</summary>
    /// <param name="volume">Requested NostalgicPlayer volume (0..256).</param>
    public override void SetMasterVolume(int volume) { }

    /// <summary>Binds a new <see cref="SoundStream"/> and configures native 48 kHz stereo output.</summary>
    /// <param name="soundStream">Incoming NostalgicPlayer mixer stream.</param>
    /// <param name="fileName">Source track path.</param>
    /// <param name="moduleName">Detected track title.</param>
    /// <param name="author">Detected track author.</param>
    /// <param name="errorMessage">Output error string on failure.</param>
    /// <returns><see cref="AgentResult.Ok"/> when configured cleanly.</returns>
    public override AgentResult SwitchStream(
        SoundStream soundStream,
        string fileName,
        string moduleName,
        string author,
        out string errorMessage)
    {
        Stream = soundStream;
        Stream.SetOutputFormat(new OutputInfo(
            AppConstants.MasterChannels,
            _sampleRate,
            _bufferFrames,
            SpeakerFlag.FrontLeft | SpeakerFlag.FrontRight));
        errorMessage = string.Empty;
        return AgentResult.Ok;
    }
}

/// <summary>In-memory/temp <see cref="IPlatformPath"/> preventing NostalgicPlayer from writing settings to user directories.</summary>
internal sealed class InMemoryPlatformPath : IPlatformPath
{
    readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "MyCoolPlayer", "NostalgicHost");

    /// <summary>Non-persistent temp settings directory path (not created unless explicitly requested).</summary>
    public string SettingsPath => _tempRoot;

    /// <summary>Non-persistent temp browser path (unused by audio decoders).</summary>
    public string WebBrowserPath => _tempRoot;
}

/// <summary>Minimal <see cref="IApplicationHost"/> satisfying NostalgicPlayer's DI container verification.</summary>
internal sealed class HeadlessNostalgicHost : IApplicationHost
{
    /// <summary>Provides access to the verified loader factory resolved from the static container.</summary>
    /// <param name="loaderFactory">Injected NostalgicPlayer loader factory.</param>
    public HeadlessNostalgicHost(ILoaderFactory loaderFactory)
    {
        LoaderFactory = loaderFactory;
    }

    /// <summary>Resolved NostalgicPlayer loader factory.</summary>
    public ILoaderFactory LoaderFactory { get; }

    /// <summary>No-op entry point for headless embedded hosting.</summary>
    public void Run() { }
}

/// <summary>
/// Process-wide singleton host for NostalgicPlayer's pure C# Amiga synthesis agents
/// (<see cref="FutureComposer"/>, <see cref="SoundMon"/>, and <see cref="ModuleConverter"/>).
/// </summary>
public static class NostalgicRuntime
{
    const bool IsLogEnabled = true;

    static readonly object InitLock = new();
    static ApplicationBuilder? _builder;
    static StaticAgentManager? _agentManager;
    static ILoaderFactory? _loaderFactory;

    /// <summary>Returns the static <see cref="IAgentManager"/> hosting MyCoolPlayer's registered NostalgicPlayer agents.</summary>
    internal static StaticAgentManager AgentManager
    {
        get
        {
            EnsureInitialized();
            return _agentManager!;
        }
    }

    /// <summary>Creates a fresh NostalgicPlayer <see cref="Loader"/> backed by the static agent registry.</summary>
    /// <returns>New <see cref="Loader"/> instance ready to load a track.</returns>
    internal static Loader CreateLoader()
    {
        EnsureInitialized();
        return _loaderFactory!.GetLoader();
    }

    static void EnsureInitialized()
    {
        if (_loaderFactory is not null) return;

        lock (InitLock)
        {
            if (_loaderFactory is not null) return;

            var staticManager = new StaticAgentManager(
                new FutureComposer(),
                new SoundMon(),
                new ModuleConverter());

            var builder = new ApplicationBuilder([]);
            builder.ConfigureContainer(context =>
            {
                context.Container.Options.AllowOverridingRegistrations = true;
                context.Container.RegisterInstance<IAgentManager>(staticManager);
                context.Container.RegisterInstance<IPlatformPath>(new InMemoryPlatformPath());
                context.Container.RegisterSingleton<IApplicationHost, HeadlessNostalgicHost>();
            });

            var host = (HeadlessNostalgicHost)builder.Build();
            _builder = builder;
            _agentManager = staticManager;
            _loaderFactory = host.LoaderFactory;

            Log("NostalgicRuntime initialized static agents: FutureComposer, SoundMon, ModuleConverter", isRun: IsLogEnabled);
        }
    }
}
