using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fantasy.ConfigTable;
using Fantasy.DataStructure.Dictionary;

// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy;

/// <summary>
/// 本地服务器部署配置，各配置表至少需要一条。
/// </summary>
public sealed class ServerConfig
{
    #region Member variable
    
    [JsonInclude]
    [JsonPropertyName("machines")]
    private MachineConfig[] _machines { get; init; } = [];
    
    [JsonInclude]
    [JsonPropertyName("processes")]
    private ProcessConfig[] _processes { get; init; } = [];
    
    [JsonInclude]
    [JsonPropertyName("worlds")]
    private WorldConfig[] _worlds { get; init; } = [];
    
    [JsonInclude]
    [JsonPropertyName("scenes")]
    private SceneConfig[] _scenes { get; init; } = [];
    
    [JsonIgnore]
    private UInt32FrozenDictionary<MachineConfig> _machinesDictionary;
    
    [JsonIgnore]
    private UInt32FrozenDictionary<ProcessConfig> _processesDictionary;
    
    [JsonIgnore]
    private UInt32FrozenDictionary<WorldConfig> _worldsDictionary;
    
    [JsonIgnore]
    private UInt32FrozenDictionary<SceneConfig> _scenesDictionary;

    #endregion
    
    // 嵌套写法的配置文件转换过来时用。
    internal static ServerConfig Create(MachineConfig[] machines, ProcessConfig[] processes, WorldConfig[] worlds, SceneConfig[] scenes)
    {
        return new ServerConfig { _machines = machines, _processes = processes, _worlds = worlds, _scenes = scenes };
    }

    #region Machines

    /// <summary>
    /// 根据Id获取MachineConfig
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="KeyNotFoundException"></exception>
    public MachineConfig GetMachine(uint id)
    {
        if (_machinesDictionary.TryGetValue(id, out var config))
        {
            return config;
        }
        
        throw new KeyNotFoundException($"No machineConfig found for id {id}");
    }
    
    /// <summary>
    /// 根据Id获取MachineConfig
    /// </summary>
    /// <param name="id"></param>
    /// <param name="config"></param>
    /// <returns></returns>
    public bool TryGetMachine(uint id, out MachineConfig config)
    {
        return _machinesDictionary.TryGetValue(id, out config);
    }

    /// <summary>
    /// 获取所有MachineConfig
    /// </summary>
    /// <returns></returns>
    public IReadOnlyList<MachineConfig> GetMachines()
    {
        return _machines;
    }

    #endregion
    
    #region Processes

    /// <summary>
    /// 根据Id获取ProcessConfig
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="KeyNotFoundException"></exception>
    public ProcessConfig GetProcess(uint id)
    {
        if (_processesDictionary.TryGetValue(id, out var config))
        {
            return config;
        }
        
        throw new KeyNotFoundException($"No processConfig found for id {id}");
    }
    
    /// <summary>
    /// 根据Id获取ProcessConfig
    /// </summary>
    /// <param name="id"></param>
    /// <param name="config"></param>
    /// <returns></returns>
    public bool TryGetProcess(uint id, out ProcessConfig config)
    {
        return _processesDictionary.TryGetValue(id, out config);
    }
    
    /// <summary>
    /// 按照startupGroup寻找属于startupGroup组的ProcessConfig
    /// </summary>
    /// <param name="startupGroup">startupGroup</param>
    /// <returns></returns>
    public IReadOnlySet<ProcessConfig> TryGetProcess(uint startupGroup)
    {
        var hashSet = new HashSet<ProcessConfig>();
        foreach (var kv in _processesDictionary)
        {
            if (kv.Value.StartupGroup == startupGroup)
            {
                hashSet.Add(kv.Value);
            }
        }
        return hashSet;
    }
    
    /// <summary>
    /// 按启动顺序返回要启动的ProcessConfig：StartupOrder小的在前，相同时按配置文件里的先后。
    /// </summary>
    /// <param name="startupGroup">只取这个启动组的进程；0表示全部。</param>
    /// <returns></returns>
    public IReadOnlyList<ProcessConfig> GetProcessesInStartupOrder(uint startupGroup = 0)
    {
        // OrderBy 是稳定排序，StartupOrder 相同的保持配置文件里的先后。
        return _processes
            .Where(process => startupGroup == 0 || process.StartupGroup == startupGroup)
            .OrderBy(process => process.StartupOrder)
            .ToArray();
    }

    /// <summary>
    /// 获取所有ProcessConfig
    /// </summary>
    /// <returns></returns>
    public IReadOnlyList<ProcessConfig> GetProcesses()
    {
        return _processes;
    }

    #endregion
    
    #region Worlds

    /// <summary>
    /// 根据Id获取WorldConfig
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="KeyNotFoundException"></exception>
    public WorldConfig GetWorldConfig(uint id)
    {
        if (_worldsDictionary.TryGetValue(id, out var config))
        {
            return config;
        }
        
        throw new KeyNotFoundException($"No config found for id {id}");
    }
    
    /// <summary>
    /// 根据Id获取WorldConfig
    /// </summary>
    /// <param name="id"></param>
    /// <param name="config"></param>
    /// <returns></returns>
    public bool TryGetWorldConfig(uint id, out WorldConfig config)
    {
        return _worldsDictionary.TryGetValue(id, out config);
    }
    
    /// <summary>
    /// 获取所有WorldConfig
    /// </summary>
    /// <returns></returns>
    public IReadOnlyList<WorldConfig> GetWorlds()
    {
        return _worlds;
    }

    #endregion
    
    #region Scenes

    /// <summary>
    /// 根据Id获取SceneConfig
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="KeyNotFoundException"></exception>
    public SceneConfig GetScene(uint id)
    {
        if (_scenesDictionary.TryGetValue(id, out var config))
        {
            return config;
        }
        
        throw new KeyNotFoundException($"No sceneConfig found for id {id}");
    }
    
    /// <summary>
    /// 根据Id获取SceneConfig
    /// </summary>
    /// <param name="id"></param>
    /// <param name="config"></param>
    /// <returns></returns>
    public bool TryGetScene(uint id, out SceneConfig config)
    {
        return _scenesDictionary.TryGetValue(id, out config);
    }

    /// <summary>
    /// 根据processId获取SceneConfig
    /// </summary>
    /// <param name="processId"></param>
    /// <returns></returns>
    public IReadOnlyList<SceneConfig> GetSceneByProcessId(uint processId)
    {
        var list = new List<SceneConfig>();
        foreach (var kv in _scenesDictionary)
        {
            var sceneConfig = kv.Value;
            if (sceneConfig.ProcessConfigId == processId)
            {
                list.Add(sceneConfig);
            }
        }

        return list;
    }
    
    /// <summary>
    /// 按启动顺序返回一个进程下的SceneConfig：StartupOrder小的在前，相同时按配置文件里的先后。
    /// </summary>
    /// <param name="processId"></param>
    /// <returns></returns>
    public IReadOnlyList<SceneConfig> GetScenesInStartupOrder(uint processId)
    {
        // OrderBy 是稳定排序，StartupOrder 相同的保持配置文件里的先后。
        return _scenes
            .Where(scene => scene.ProcessConfigId == processId)
            .OrderBy(scene => scene.StartupOrder)
            .ToArray();
    }

    /// <summary>
    /// 根据processId获取SceneConfig
    /// </summary>
    /// <param name="worldId"></param>
    /// <returns></returns>
    public IReadOnlyList<SceneConfig> GetSceneByWorld(uint worldId)
    {
        var list = new List<SceneConfig>();
        foreach (var kv in _scenesDictionary)
        {
            var sceneConfig = kv.Value;
            if (sceneConfig.WorldConfigId == worldId)
            {
                list.Add(sceneConfig);
            }
        }

        return list;
    }

    /// <summary>
    /// 根据sceneType获取SceneConfig
    /// </summary>
    /// <param name="sceneType"></param>
    /// <returns></returns>
    public IReadOnlyList<SceneConfig> GetSceneBySceneType(string sceneType)
    {
        var list = new List<SceneConfig>();
        foreach (var kv in _scenesDictionary)
        {
            var sceneConfig = kv.Value;
            if (sceneConfig.SceneType == sceneType)
            {
                list.Add(sceneConfig);
            }
        }
    
        return list;
    }

    /// <summary>
    /// 根据world和sceneType获取SceneConfig
    /// </summary>
    /// <param name="worldId"></param>
    /// <param name="sceneType"></param>
    /// <returns></returns>
    public IReadOnlyList<SceneConfig> GetSceneBySceneType(uint worldId, string sceneType)
    {
        var list = new List<SceneConfig>();
        foreach (var kv in _scenesDictionary)
        {
            var sceneConfig = kv.Value;
            if (sceneConfig.WorldConfigId == worldId && sceneConfig.SceneType == sceneType)
            {
                list.Add(sceneConfig);
            }
        }
        
        return list;
    }
    
    /// <summary>
    /// 获取所有SceneConfig
    /// </summary>
    /// <returns></returns>
    public IReadOnlyList<SceneConfig> GetScenes()
    {
        return _scenes;
    }

    #endregion

    #region Validate

    // nested：配置文件用的是嵌套写法。两种写法的字段名不同，报错时要用使用者实际写的那个名字。
    internal void Validate(bool nested = false)
    {
        // 平铺写法的四张表都在 server 下面；嵌套写法的 worlds、machines 在最外层。
        var root = nested ? string.Empty : "server.";
        string Name(string flat, string nestedName) => nested ? nestedName : flat;

        var machines = Index(_machines, machine => machine.Id, root + "machines");
        var processes = Index(_processes, process => process.Id, root + "processes");
        var worlds = Index(_worlds, world => world.Id, root + "worlds", positiveId: false);
        var scenes = Index(_scenes, scene => scene.Id, root + "scenes");

        foreach (var machine in _machines)
        {
            ValidateIP(machine.OuterIP, $"{root}machines[{machine.Id}].outerIP");
            ValidateIP(machine.OuterBindIP, $"{root}machines[{machine.Id}].outerBindIP");
            ValidateIP(machine.InnerBindIP, $"{root}machines[{machine.Id}].innerBindIP");
        }

        foreach (var process in _processes)
        {
            if (!machines.ContainsKey(process.MachineId))
            {
                throw new JsonException(
                    $"{root}processes[{process.Id}].machineId references unknown machine {process.MachineId}");
            }
        }

        foreach (var world in _worlds)
        {
            if (string.IsNullOrWhiteSpace(world.WorldName))
            {
                throw new JsonException($"{root}worlds[{world.Id}].{Name("worldName", "name")} must not be empty");
            }
            
            if (world.Databases == null)
            {
                throw new JsonException($"{root}worlds[{world.Id}].databases must be an array");
            }

            var databaseNames = new HashSet<string>(StringComparer.Ordinal);
            var hasDefaultDatabase = false;
            foreach (var database in world.Databases)
            {
                if (database == null || string.IsNullOrWhiteSpace(database.DbType) || string.IsNullOrWhiteSpace(database.DbName))
                {
                    throw new JsonException($"{root}worlds[{world.Id}].databases requires {Name("dbType and dbName", "type and name")}");
                }
                
                if (!databaseNames.Add(database.DbName))
                {
                    throw new JsonException(
                        $"{root}worlds[{world.Id}].databases contains duplicate {Name("dbName", "name")} '{database.DbName}'");
                }
                
                if (database.IsDefault && hasDefaultDatabase)
                {
                    throw new JsonException($"{root}worlds[{world.Id}].databases has more than one default database");
                }
                
                hasDefaultDatabase |= database.IsDefault;
            }
        }

        var ports = new HashSet<(uint MachineId, int Port)>();
       
        foreach (var scene in _scenes)
        {
            var path = $"{root}scenes[{scene.Id}]";
            
            if (!processes.TryGetValue(scene.ProcessConfigId, out var process))
            {
                throw new JsonException($"{path}.processConfigId references unknown process {scene.ProcessConfigId}");
            }
            
            if (!worlds.ContainsKey(scene.WorldConfigId))
            {
                throw new JsonException($"{path}.{Name("worldConfigId", "world")} references unknown world {scene.WorldConfigId}");
            }
            
            if (string.IsNullOrWhiteSpace(scene.SceneType))
            {
                throw new JsonException($"{path}.{Name("sceneType", "type")} must not be empty");
            }
            
            if (scene.NetworkProtocol is not ("" or "TCP" or "KCP" or "WebSocket" or "HTTP"))
            {
                throw new JsonException(nested
                    ? $"{path}.outer.protocol must be TCP, KCP, WebSocket or HTTP"
                    : $"{path}.networkProtocol must be TCP, KCP, WebSocket, HTTP or an empty string");
            }
            
            if (scene.InnerPort is <= 0 or > 65535)
            {
                throw new JsonException($"{path}.innerPort must be between 1 and 65535");
            }
            
            if (scene.OuterPort is < 0 or > 65535 || (scene.OuterPort > 0 && scene.NetworkProtocol.Length == 0))
            {
                throw new JsonException(nested
                    ? $"{path}.outer.port must be between 1 and 65535"
                    : $"{path}.outerPort must be between 0 and 65535 and requires networkProtocol when nonzero");
            }
            
            if (!ports.Add((process.MachineId, scene.InnerPort)))
            {
                throw new JsonException($"{path}.innerPort {scene.InnerPort} conflicts on machine {process.MachineId}");
            }
            
            if (scene.OuterPort > 0 && !ports.Add((process.MachineId, scene.OuterPort)))
            {
                throw new JsonException($"{path}.{Name("outerPort", "outer.port")} {scene.OuterPort} conflicts on machine {process.MachineId}");
            }
        }
        
        _machinesDictionary = new UInt32FrozenDictionary<MachineConfig>(machines);
        _processesDictionary = new UInt32FrozenDictionary<ProcessConfig>(processes);
        _worldsDictionary = new UInt32FrozenDictionary<WorldConfig>(worlds);
        _scenesDictionary = new UInt32FrozenDictionary<SceneConfig>(scenes);
    }

    private static Dictionary<uint, T> Index<T>(T[] items, Func<T, uint> getId, string table, bool positiveId = true) where T : class
    {
        if (items == null || items.Length == 0)
        {
            throw new JsonException($"{table} must contain at least one entry");
        }

        var result = new Dictionary<uint, T>();
        
        foreach (var item in items)
        {
            if (item == null)
            {
                throw new JsonException($"{table} must not contain null entries");
            }
            
            var id = getId(item);
            
            if (positiveId && id == 0)
            {
                throw new JsonException($"{table}.id must be greater than 0");
            }
            
            if (!result.TryAdd(id, item))
            {
                throw new JsonException($"{table} contains duplicate id {id}");
            }
        }
        
        return result;
    }

    private static void ValidateIP(string value, string path)
    {
        if (!IPAddress.TryParse(value, out _))
        {
            throw new JsonException($"{path} must be a valid IP address");
        }
    }

    #endregion
}
