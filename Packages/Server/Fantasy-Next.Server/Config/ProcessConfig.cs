namespace Fantasy.ConfigTable;

/// <summary>
/// 表示一个进程配置信息
/// </summary>
public sealed class ProcessConfig
{
    /// <summary>
    /// 进程Id
    /// </summary>
    public uint Id { get; init; } 
    
    /// <summary>
    /// 所属Namespace；本地配置模式下可为0
    /// </summary>
    public uint NamespaceId { get; init; }
    
    /// <summary>
    /// 机器ID
    /// </summary>
    public uint MachineId { get; init; } 
    
    /// <summary>
    /// 启动组
    /// </summary>
    public uint StartupGroup { get; init; }

    /// <summary>
    /// 启动顺序：同一个操作系统进程里要启动多个 Process 时，数字小的先启动；相同时按配置文件里的先后。默认 0。
    /// </summary>
    public int StartupOrder { get; init; }
}