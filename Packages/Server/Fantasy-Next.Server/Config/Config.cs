using Fantasy.Helper;

namespace Fantasy;

public static class Config
{
    public static NetworkConfig Network => _fantasyConfig.Network;
    
    public static SessionConfig Session => _fantasyConfig.Session;

    public static RoamingConfig Roaming => _fantasyConfig.Roaming;

    public static DiscoveryConfig Discovery => _fantasyConfig.Discovery;

    public static ServerConfig Server => _fantasyConfig.Server;
    
    private static FantasyConfig _fantasyConfig;

    public static async Task Initialize(string configPath)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        var configText = await FileHelper.GetTextByRelativePath(configPath);
        // 解析、展开环境变量、把嵌套或平铺的拓扑统一成 ServerConfig 并校验。
        var config = ConfigFile.Load(configText);
        
        if (config.Network.MaxMessageSize <= 0)
        {
            config.Network.MaxMessageSize = new NetworkConfig().MaxMessageSize;
        }

        if (config.Roaming.MigrateTimeout <= 0)
        {
            config.Roaming.MigrateTimeout = new RoamingConfig().MigrateTimeout;
        }

        if (config.Roaming.MaxPendingPackets <= 0)
        {
            config.Roaming.MaxPendingPackets = new RoamingConfig().MaxPendingPackets;
        }

        Fantasy.IdFactory.EntityIdStruct.Epoch = config.EntityIdEpoch;
        _fantasyConfig = config;
    }
}
