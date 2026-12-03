using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fantasy.ConfigTable;

namespace Fantasy;

// 配置文件的形状。部署拓扑有两种写法，加载后都变成同一个 ServerConfig：
//   嵌套（手写用）：machines 里写 processes，processes 里写 scenes，从属关系由位置决定，不用写引用的 Id。
//   平铺（工具生成用）：server 下四张表 machines / processes / worlds / scenes，靠 Id 互相引用。
internal sealed class ConfigFile
{
    public NetworkConfig Network { get; init; }
    public SessionConfig Session { get; init; }
    public RoamingConfig Roaming { get; init; }
    public DiscoveryConfig Discovery { get; init; }
    // 实体 Id 里时间的起点，比如 "2026-01-01"；没写时区的按 UTC。不写用默认值。
    public DateTime? EntityIdEpoch { get; init; }

    // 平铺写法
    public ServerConfig Server { get; init; }

    // 嵌套写法
    public MachineEntry[] Machines { get; init; }
    public WorldEntry[] Worlds { get; init; }

    internal sealed class MachineEntry
    {
        public uint Id { get; init; }
        public string OuterIP { get; init; } = string.Empty;
        public string OuterBindIP { get; init; } = string.Empty;
        public string InnerBindIP { get; init; } = string.Empty;
        public ProcessEntry[] Processes { get; init; }
    }

    internal sealed class ProcessEntry
    {
        public uint Id { get; init; }
        public uint NamespaceId { get; init; }
        public uint StartupGroup { get; init; }
        // 启动顺序，数字小的先启动，相同时按书写的先后。
        public int StartupOrder { get; init; }
        public SceneEntry[] Scenes { get; init; }
    }

    internal sealed class SceneEntry
    {
        public uint Id { get; init; }
        public string Type { get; init; } = string.Empty;
        // 所属的 World 的 Id。只配置了一个 World 时可以不写。
        public uint? World { get; init; }
        public int InnerPort { get; init; }
        // 启动顺序，数字小的先启动，相同时按书写的先后。
        public int StartupOrder { get; init; }
        // 对外的网络。不对外的 Scene 不写这一项。
        public OuterEntry Outer { get; init; }
    }

    internal sealed class OuterEntry
    {
        public string Protocol { get; init; } = string.Empty;
        public int Port { get; init; }
    }

    internal sealed class WorldEntry
    {
        public uint Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public uint NamespaceId { get; init; }
        public uint GroupId { get; init; }
        public DatabaseEntry[] Databases { get; init; }
    }

    internal sealed class DatabaseEntry
    {
        public string Name { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Connection { get; init; } = string.Empty;
        public bool Default { get; init; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static FantasyConfig Load(string text)
    {
        if (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }) is not JsonObject root)
        {
            throw new JsonException("Invalid Fantasy config file format: expected a JSON object");
        }

        ExpandEnvironmentVariables(root, string.Empty);
        var file = root.Deserialize<ConfigFile>(Options);
        ServerConfig server;
        var nested = file.Machines != null || file.Worlds != null;

        if (nested)
        {
            if (file.Server != null)
            {
                throw new JsonException("Use either the nested layout (machines / worlds at the top level) or the flat layout (server), not both");
            }

            server = file.ToServerConfig();
        }
        else
        {
            server = file.Server ?? throw new JsonException("The config must contain machines and worlds (nested layout) or server (flat layout)");
        }

        server.Validate(nested);

        if (file.Discovery is { AdvertiseIP.Length: > 0 } && !System.Net.IPAddress.TryParse(file.Discovery.AdvertiseIP, out _))
        {
            throw new JsonException("discovery.advertiseIP must be a valid IP address");
        }

        var epoch = Fantasy.IdFactory.EntityIdStruct.DefaultEpoch;

        if (file.EntityIdEpoch is { } configured)
        {
            epoch = new DateTimeOffset(configured.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(configured, DateTimeKind.Utc) : configured.ToUniversalTime()).ToUnixTimeSeconds();
        }

        // Id 里的时间只有 31 位秒：起点在未来会得到负数，超过约 68 年会溢出，两种都会生成错误的 Id。
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - epoch is <= 0 or > int.MaxValue)
        {
            throw new JsonException("entityIdEpoch must be a time in the past, no more than about 68 years ago (and the system clock must not be earlier than it)");
        }

        return new FantasyConfig { Network = file.Network, Session = file.Session, Roaming = file.Roaming, Discovery = file.Discovery, Server = server, EntityIdEpoch = epoch };
    }

    private ServerConfig ToServerConfig()
    {
        var machines = new List<MachineConfig>();
        var processes = new List<ProcessConfig>();
        var scenes = new List<SceneConfig>();
        var worlds = new List<WorldConfig>();

        foreach (var world in Worlds ?? [])
        {
            Require(world, "worlds");
            worlds.Add(new WorldConfig
            {
                Id = world.Id, NamespaceId = world.NamespaceId, GroupId = world.GroupId, WorldName = world.Name,
                Databases = (world.Databases ?? []).Select(database => new DatabaseConfig
                {
                    DbName = Require(database, $"worlds[{world.Id}].databases").Name, DbType = database.Type,
                    DbConnection = database.Connection ?? string.Empty, IsDefault = database.Default
                }).ToArray()
            });
        }

        foreach (var machine in Machines ?? [])
        {
            Require(machine, "machines");
            machines.Add(new MachineConfig { Id = machine.Id, OuterIP = machine.OuterIP, OuterBindIP = machine.OuterBindIP, InnerBindIP = machine.InnerBindIP });

            foreach (var process in machine.Processes ?? [])
            {
                Require(process, $"machines[{machine.Id}].processes");
                processes.Add(new ProcessConfig { Id = process.Id, NamespaceId = process.NamespaceId, MachineId = machine.Id, StartupGroup = process.StartupGroup, StartupOrder = process.StartupOrder });

                foreach (var scene in process.Scenes ?? [])
                {
                    var path = $"scenes[{Require(scene, $"processes[{process.Id}].scenes").Id}]";

                    if (scene.Outer != null && (string.IsNullOrWhiteSpace(scene.Outer.Protocol) || scene.Outer.Port <= 0))
                    {
                        throw new JsonException($"{path}.outer needs both protocol and port; leave outer out for a scene without an outer network");
                    }

                    // 只有一个 World 时不用每个 Scene 都写一遍。
                    var worldId = scene.World ?? (worlds.Count == 1
                        ? worlds[0].Id
                        : throw new JsonException($"{path}.world is required when there is more than one world"));

                    var config = new SceneConfig
                    {
                        Id = scene.Id, ProcessConfigId = process.Id, WorldConfigId = worldId, SceneType = scene.Type, InnerPort = scene.InnerPort, StartupOrder = scene.StartupOrder,
                        NetworkProtocol = scene.Outer?.Protocol ?? string.Empty, OuterPort = scene.Outer?.Port ?? 0
                    };
                    // PeerId 是在反序列化之后算出来的，这里手动构造要自己调用一次。
                    config.OnDeserialized();
                    scenes.Add(config);
                }
            }
        }

        return ServerConfig.Create(machines.ToArray(), processes.ToArray(), worlds.ToArray(), scenes.ToArray());
    }

    private static T Require<T>(T entry, string path) where T : class
    {
        return entry ?? throw new JsonException($"{path} must not contain null");
    }

    private static readonly Regex EnvironmentVariable = new(@"\$\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

    // 字符串值里的 ${NAME} 换成环境变量 NAME 的值：数据库连接串这类带密码的内容不用写进配置文件。注释里的不受影响。
    private static void ExpandEnvironmentVariables(JsonNode node, string path)
    {
        switch (node)
        {
            case JsonObject jsonObject:
            {
                foreach (var name in jsonObject.Select(static property => property.Key).ToArray())
                {
                    var childPath = path.Length == 0 ? name : $"{path}.{name}";

                    if (Expand(jsonObject[name], childPath) is { } expanded)
                    {
                        jsonObject[name] = expanded;
                    }
                    else
                    {
                        ExpandEnvironmentVariables(jsonObject[name], childPath);
                    }
                }

                break;
            }
            case JsonArray jsonArray:
            {
                for (var i = 0; i < jsonArray.Count; i++)
                {
                    if (Expand(jsonArray[i], $"{path}[{i}]") is { } expanded)
                    {
                        jsonArray[i] = expanded;
                    }
                    else
                    {
                        ExpandEnvironmentVariables(jsonArray[i], $"{path}[{i}]");
                    }
                }

                break;
            }
        }
    }

    // 不是字符串，或者字符串里没有 ${...} 时返回 null。
    private static string Expand(JsonNode node, string path)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text) || !text.Contains("${", StringComparison.Ordinal))
        {
            return null;
        }

        return EnvironmentVariable.Replace(text, match => Environment.GetEnvironmentVariable(match.Groups[1].Value)
            ?? throw new JsonException($"{path} refers to the environment variable '{match.Groups[1].Value}', which is not set"));
    }
}
