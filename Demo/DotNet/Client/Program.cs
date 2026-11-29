using Fantasy;
using Fantasy.Generated;

// 用法：先启动 Server，再运行 Client。
//   dotnet run            运行全部例子
//   dotnet run -- 2 5     只运行 2 号和 5 号例子
// 有例子失败时退出码为 1，可以直接当作框架的冒烟测试。
var only = args.Select(int.Parse).ToArray();

// Client.Run 启动客户端，并让入口里每次 await 之后都回到当前线程，写法和单线程程序一样。
Fantasy.Client.Run(async () =>
{
    // 注册源生成器生成的协议、消息处理器等，必须最先调用。
    await new Client_AssemblyInitializer().Initialize();

    Console.WriteLine("Fantasy 框架演示，包含以下例子：");
    Examples.PrintList();

    var failed = await Examples.Run(only);

    Console.WriteLine();
    Console.WriteLine(failed == 0 ? "全部例子通过。" : $"有 {failed} 个例子失败。");
    Environment.ExitCode = failed == 0 ? 0 : 1;
});
