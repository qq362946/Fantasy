using Fantasy.Database;

namespace Fantasy;

/// <summary>
/// Scene 所属的世界：持有这个世界配置的全部数据库（WorldConfig.Databases）。每个 Scene 一个，随 Scene 销毁。
/// </summary>
public sealed class World : IDisposable
{
    private readonly Dictionary<string, IDatabase> _databases = new();

    /// <summary>
    /// WorldConfig 的 Id。
    /// </summary>
    public uint Id { get; }

    public string Name { get; }

    /// <summary>
    /// 默认数据库：配置里标了 IsDefault 的那个，没有标时是第一个。一个数据库都没连上时为 null。
    /// </summary>
    public IDatabase Database { get; private set; }

    /// <summary>
    /// 按数据库名取数据库。
    /// </summary>
    public bool TryGetDatabase(string name, out IDatabase database) => _databases.TryGetValue(name, out database);

    private World(Scene scene, ConfigTable.WorldConfig config)
    {
        Id = config.Id;
        Name = config.WorldName;

        foreach (var databaseConfig in config.Databases)
        {
            if (string.IsNullOrWhiteSpace(databaseConfig.DbConnection))
            {
                continue;
            }

            switch (databaseConfig.DbType.ToLowerInvariant())
            {
                case "mongodb":
                case "mongo":
                {
                    try
                    {
                        _databases[databaseConfig.DbName] = new MongoDatabase(scene, databaseConfig.DbConnection, databaseConfig.DbName, this);
                    }
                    catch (Exception e)
                    {
                        // 连接字符串写错时在这里就会失败。一个数据库配置错了不影响其他数据库和 Scene 启动。
                        Log.Error($"Database '{databaseConfig.DbName}' could not be set up for scene {scene.SceneType} (id {scene.SceneConfigId}), world {Name} (id {Id}). Check the connection string.\n{e.Message}");
                    }

                    break;
                }
                default:
                {
                    Log.Error($"Database '{databaseConfig.DbName}' of world {Name} (id {Id}) has an unsupported type '{databaseConfig.DbType}'. Only MongoDB is supported.");
                    break;
                }
            }
        }

        if (config.DefaultDatabase is { } defaultConfig && _databases.TryGetValue(defaultConfig.DbName, out var database))
        {
            Database = database;
        }
    }

    /// <summary>
    /// 世界没有配置，或者没有配置任何数据库时返回 null。
    /// </summary>
    internal static World Create(Scene scene, uint worldConfigId)
    {
        return Config.Server.TryGetWorldConfig(worldConfigId, out var config) && config.Databases.Length > 0 ? new World(scene, config) : null;
    }

    public void Dispose()
    {
        Database = null;

        foreach (var pair in _databases)
        {
            try
            {
                pair.Value.Dispose();
            }
            catch (Exception e)
            {
                Log.Error($"World {Id} database {pair.Key}: dispose failed.\n{e}");
            }
        }

        _databases.Clear();
    }
}
