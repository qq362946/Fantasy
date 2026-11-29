namespace Fantasy.Commands;

public sealed class CommandLineOptions
{
    /// <summary>
    /// 指定进程 ID，对应 ProcessConfig 的 ID。
    /// </summary>
    public uint ProcessId { get; internal init; }

    /// <summary>
    /// 进程类型：Game；Robot 暂未支持。
    /// </summary>
    public string ProcessType { get; internal init; } = "Game";

    /// <summary>
    /// Develop：启动所有进程；Release：根据 ProcessId 启动进程。
    /// </summary>
    public string RuntimeMode { get; internal init; } = "Develop";

    /// <summary>
    /// 启动组。
    /// </summary>
    public uint StartupGroup { get; internal init; }
    
    /// <summary>
    /// 配置文件路径。
    /// </summary>
    public string ConfigPath { get; internal init; }

    /// <summary>
    /// 服务发现名字，不为空时覆盖配置文件的 discovery.provider。
    /// </summary>
    public string Discovery { get; internal init; } = string.Empty;
}