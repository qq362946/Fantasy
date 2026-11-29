namespace Fantasy.Discovery;

/// <summary>
/// 服务发现实现（Consul、etcd、Nacos、K8s 等）。用 Host.AddSceneDiscovery 注册，
/// 再用配置文件的 discovery.provider 或启动参数 --discovery 选中它。
/// </summary>
public interface ISceneDiscovery : IAsyncDisposable
{
    /// <summary>
    /// 连接注册中心，把现有的全部 Scene 用 Reset 交给 directory，之后持续把变化推给它。
    /// 返回之前第一次 Reset 必须已经完成：框架等它返回后才启动本进程的 Scene。
    /// 监听断线重连后，应该再 Reset 一次全量，由框架计算差异。
    /// </summary>
    Task StartAsync(ISceneDirectorySink directory, CancellationToken cancellationToken);

    /// <summary>
    /// 注册本进程的一个 Scene，在它开始监听之后调用。续租、心跳由实现负责。
    /// 同一个 SceneId 已经被 Epoch 不同的实例占用时必须抛出异常，不能覆盖，否则消息会发到错误的实例。
    /// </summary>
    Task RegisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken);

    /// <summary>
    /// 注销本进程的一个 Scene，在关闭 Scene 之前调用。只应删除 Epoch 相同的记录。
    /// </summary>
    Task DeregisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken);
}

/// <summary>
/// 框架的 Scene 目录，服务发现实现通过它推送变化。可以在任意线程调用。
/// </summary>
public interface ISceneDirectorySink
{
    /// <summary>
    /// 用全量替换目录，框架计算出增加、删除和变化的部分。
    /// </summary>
    void Reset(IEnumerable<SceneEndpoint> endpoints);

    /// <summary>
    /// 增加或更新一个 Scene。
    /// </summary>
    void Upsert(SceneEndpoint endpoint);

    /// <summary>
    /// 删除一个 Scene；不存在时什么也不做。
    /// </summary>
    void Remove(uint sceneId);

    /// <summary>
    /// 本进程注册过的 Scene 被另一个实例占走了（比如和注册中心断开太久，记录过期后被别人注册）。
    /// 框架记录错误并让整个进程失败退出：同一个 SceneId 不能有两个实例同时对外服务。
    /// </summary>
    void Lost(SceneEndpoint endpoint, string reason);
}
