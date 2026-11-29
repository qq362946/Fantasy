using Fantasy.Generated;

// 注册本程序集（控制器、HttpLifecycle 都在这里），然后启动服务器。
await new Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
