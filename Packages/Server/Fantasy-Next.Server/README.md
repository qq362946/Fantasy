# Fantasy-Next.Server

中文说明见包内的 `README.zh-CN.md`。

The server framework of Fantasy-Next, built on .NET 10/11, for developing distributed game servers. The matching .NET client is `Fantasy-Next.DotNet`.

## Features

- **Networking**: TCP, KCP, WebSocket and HTTP (based on ASP.NET Core). Scenes in the same process talk over a local channel.
- **Scenes and entities**: the server is split into Scenes (Gate, Map, ...). Each Scene runs on a single thread, and logic is organized with Entities and components.
- **Message handling**: message handlers, RPC request/response, and inner communication between servers.
- **Roaming and transfer**: client messages are forwarded by the Gate to the Map the player is in. While a player transfers between Maps, messages are queued in order and none are lost.
- **Database**: MongoDB, configured per World.
- **Service discovery**: uses the config file by default; plug in a registry with `Host.AddSceneDiscovery`.
- **Serialization**: MemoryPack and ProtoBuf.
- **Source generator**: shipped with the package. Registration code for protocols, message handlers and entity systems is generated at compile time, with no runtime reflection.

## Installation

```bash
dotnet add package Fantasy-Next.Server
```

After installation the package takes care of the following:

- Adds the `FANTASY` compilation symbol. The source generator only generates code in projects that define it.
- On the first build of an entry project (`OutputType` is `Exe`/`WinExe`), creates `Fantasy.jsonc` and `Fantasy.schema.json` in the project directory, and copies `Fantasy.jsonc` to the output directory on build and publish.
  - An existing `Fantasy.jsonc` is never overwritten. `Fantasy.schema.json` is updated with the package version and is used for editor completion and validation.
  - Add `<FantasyCopyConfig>true</FantasyCopyConfig>` or `false` to a csproj to force copying on or off.
- Class libraries that only reference this package indirectly (for example Hotfix referencing Entity) can use the source generator too.

## Quick start

```csharp
using Fantasy.Generated;

// Registers the generated code; must be called first. The class name is "<AssemblyName>_AssemblyInitializer".
await new Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
```

Configure Worlds, machines, processes and Scenes in `Fantasy.jsonc`. On startup the server reads `Fantasy.jsonc` from the output directory by default.

A message handler:

```csharp
[Message("Gate")]
public sealed class C2G_TestMessageHandler : Message<C2G_TestMessage>
{
    protected override async FTask Run(Session session, C2G_TestMessage message)
    {
        Log.Debug($"Received {message}");
        await FTask.CompletedTask;
    }
}
```

For complete demos (server + client, including roaming, transfer and Scene lifecycle) and the protocol export tool, see the repository:
https://github.com/qq362946/Fantasy
