using System.CommandLine;

namespace Fantasy.Commands;

public sealed class ServerCommand : RootCommand
{
    public ServerCommand() : base("Fantasy Server Startup Parameters")
    {
        var processIdOption = new Option<uint>("--pid", "-p")
        {
            Description = "进程 ID,对应 ProcessConfig 的 ID，只支持单个 ID",
            DefaultValueFactory = _ => 0u
        };

        var processTypeOption = new Option<string>("--processType", "-a")
        {
            Description = "进程类型,Game；Robot 暂未支持",
            DefaultValueFactory = _ => "Game"
        };

        var runtimeModeOption = new Option<string>("--runtimeMode", "-m")
        {
            Description = "Develop:启动所有进程；Release:根据 ProcessId 启动进程",
            DefaultValueFactory = _ => "Develop"
        };

        var startupGroupOption = new Option<uint>("--startupGroup", "-g")
        {
            Description = "启动组:用来指定启动的进程组",
            DefaultValueFactory = _ => 0
        };
        
        var configOption = new Option<string>("--config", "-c")
        {
            Description = "配置文件路径,支持相对和绝对路径",
            DefaultValueFactory = _ => Path.Combine(AppContext.BaseDirectory, "Fantasy.jsonc")
        };

        var discoveryOption = new Option<string>("--discovery", "-d")
        {
            Description = "服务发现名字,用 Host.AddSceneDiscovery 注册,覆盖配置文件的 discovery.provider；不写时按配置文件",
            DefaultValueFactory = _ => string.Empty
        };

        Options.Add(processIdOption);
        Options.Add(processTypeOption);
        Options.Add(runtimeModeOption);
        Options.Add(startupGroupOption);
        Options.Add(configOption);
        Options.Add(discoveryOption);
        
        SetAction(result =>
        {
            Host.CommandLineOptions = new CommandLineOptions
            {
                ProcessId = result.GetValue(processIdOption),
                ProcessType = result.GetValue(processTypeOption)!,
                RuntimeMode = result.GetValue(runtimeModeOption)!,
                StartupGroup = result.GetValue(startupGroupOption),
                ConfigPath = result.GetValue(configOption),
                Discovery = result.GetValue(discoveryOption)!,
            };
        });
    }
}
