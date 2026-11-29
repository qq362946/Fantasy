namespace Fantasy.Discovery;

/// <summary>
/// 只用配置表：启动时把配置表里的全部 Scene 放进目录，之后不再变化。没有配置服务发现时使用。
/// </summary>
internal sealed class StaticSceneDiscovery : ISceneDiscovery
{
    public Task StartAsync(ISceneDirectorySink directory, CancellationToken cancellationToken)
    {
        var server = Config.Server;
        // 沿用原来的寻址方式：用 innerBindIP 连接。
        directory.Reset(server.GetScenes().Select(scene =>
        {
            var machine = server.GetMachine(server.GetProcess(scene.ProcessConfigId).MachineId);
            return SceneEndpoint.Create(scene, machine, machine.InnerBindIP, 0);
        }));
        return Task.CompletedTask;
    }

    // 配置表里已经有本进程的 Scene，不需要注册。
    public Task RegisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DeregisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
