// See https://aka.ms/new-console-template for more information

using Fantasy.Generated;

await new Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);