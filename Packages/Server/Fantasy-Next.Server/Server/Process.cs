using System.Collections.Concurrent;
using Fantasy.ConfigTable;
using Fantasy.Exceptions;

namespace Fantasy;

/// <summary>
/// 一个进程的实例
/// </summary>
public sealed class Process
{
    /// <summary>
    /// 当前进程的Id
    /// </summary>
    public readonly uint Id;
    
    /// <summary>
    /// 进程关联的MachineId
    /// </summary>
    public readonly uint MachineId;
    
    /// <summary>
    /// 当前进程下的 Scene
    /// </summary>
    private readonly ConcurrentDictionary<UInt128, Scene> _scenes = new ();

    internal ICollection<Scene> Scenes => _scenes.Values;

    private Process() { }

    private Process(uint id, uint machineId)
    {
        Id = id;
        MachineId = machineId;
    }

    internal static async Task<Process> Create(uint processConfigId)
    {
        if (!Config.Server.TryGetProcess(processConfigId, out var processConfig))
        {
            throw new NotFoundProcessConfigException($"not found processConfig by Id:{processConfigId}");
        }

        if (!Config.Server.TryGetMachine(processConfig.MachineId, out var machineConfig))
        {
            throw new NotFoundMachineConfigException($"not found processConfig by Id:{processConfigId}");
        }
        
        var process = new Process(processConfigId, processConfig.MachineId);
        // 按 startupOrder 一个一个启动：前一个 Scene 启动完成后才启动下一个。
        var sceneConfigs = Config.Server.GetScenesInStartupOrder(processConfigId);

        try
        {
            foreach (var sceneConfig in sceneConfigs)
            {
                await Scene.CreateAsync(process, machineConfig, sceneConfig);
            }
        }
        catch
        {
            await process.Close();
            throw;
        }
        
        Log.Info($"Process:{processConfigId} Startup Complete SceneCount:{sceneConfigs.Count}");
        return process;
    }

    public async Task Close()
    {
        if (_scenes.Count > 0)
        {
            var tasks = new List<Task>();
            var scenes = _scenes.Values.ToArray();
        
            foreach (var scene in scenes)
            {
                tasks.Add(RemoveScene(scene.PeerId, true));
            }
        
            await Task.WhenAll(tasks);
            _scenes.Clear();
        }
    }
    
    internal bool TryGetScene(UInt128 peerId, out Scene scene) => _scenes.TryGetValue(peerId, out scene);

    internal void AddScene(Scene scene)
    {
        if (!_scenes.TryAdd(scene.PeerId, scene))
        {
            throw new InvalidOperationException($"Duplicate Scene Address: {scene.PeerId}.");
        }
    }

    internal Task RemoveScene(UInt128 peerId, bool isDispose)
    {
        if (!_scenes.Remove(peerId, out var scene) || !isDispose || scene.IsDisposed)
        {
            return Task.CompletedTask;
        }
        
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (ReferenceEquals(System.Threading.SynchronizationContext.Current, scene.Context))
        {
            scene.DisposeAsync(completion);
        }
        else
        {
            scene.Context.Post(() => scene.DisposeAsync(completion));
        }
        
        return completion.Task;
    }
}
