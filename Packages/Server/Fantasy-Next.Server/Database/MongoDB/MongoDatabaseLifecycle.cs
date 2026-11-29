using MongoDB.Driver;

namespace Fantasy.Database;

/// <summary>
/// MongoDB 数据库的生命周期。继承它、重写用得到的方法，再标上 <see cref="Fantasy.Assembly.CollectibleAttribute"/>
/// （不写 Scene 表示所有 Scene，也可以写成 [Collectible("Map")] 只用于某种 Scene），框架创建 Scene 的数据库时自动调用。
/// 同一种 Scene 只能有一个；没有提供时用连接字符串直接创建客户端。
/// 只在创建 Scene 时调用：热重载不会重新创建数据库客户端。
/// </summary>
public abstract class MongoDatabaseLifecycle
{
    /// <summary>
    /// 创建 MongoClient：设置连接池、超时、认证、日志等，也可以在这里让多个数据库共用同一个客户端（连接池也就共用）。
    /// 创建客户端不会连接服务器，第一次操作时才连接。不能返回 null。
    /// </summary>
    /// <param name="scene">数据库所属的 Scene。</param>
    /// <param name="connectionString">配置里的连接字符串。</param>
    /// <param name="databaseName">数据库名。</param>
    /// <param name="world">数据库所属的 World；不属于任何 World 时为 null。</param>
    protected internal virtual MongoClient OnCreateClient(Scene scene, string connectionString, string databaseName, World world)
    {
        return new MongoClient(connectionString);
    }
}
