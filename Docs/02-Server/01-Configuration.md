# Fantasy.jsonc 配置详解

`Fantasy.jsonc` 描述服务器怎么部署，以及运行时用到的参数。默认配置是什么样、为什么这样配，见 [启动服务器](../01-Startup/01-Server.md#2-默认配置)。本文逐项说明所有字段，再给一个多机部署的例子，最后讲代码里怎么读取配置。

## 1. 文件与加载

- **从哪来**：NuGet 安装后，首次构建会在项目目录生成这个文件，之后不再覆盖；源码安装要手动复制，见 [通过源码安装](../00-Installation/02-Source.md#服务器入口项目配置文件)。
- **读哪个**：运行时读取**输出目录**里的副本。用 `-c` 指定别的文件时，相对路径也是相对于输出目录，不是当前工作目录。
- **何时读**：只在启动时读一次，修改后要重启进程。Scene 列表固定在配置里，不支持运行时增删。
- **格式**：
  - 支持 `//` 和 `/* */` 注释，不支持末尾逗号。
  - 字段名不区分大小写。
  - 运行时会**静默忽略**不认识的字段，拼错的字段名只会让该字段取默认值。所以要保留 `$schema`，靠编辑器标出这类错误。

## 2. 所有字段

下面这份配置列出了全部字段，说明写在注释里。实际使用时只写需要的部分，运行参数（`network`、`session`、`roaming`、`discovery`）都可以不写。

```jsonc
{
  // 编辑器按它提供补全和检查，路径相对于本文件，运行时忽略。
  "$schema": "./Fantasy.schema.json",

  // ───── 运行参数：全部可选，不写就用默认值 ─────

  // 实体 Id 里时间的起点，默认 "2026-01-01"；没写时区的按 UTC。必须是过去的时间，从它算起 Id 能用约 68 年。
  // 上线后不能改，所有进程必须一致，否则会生成重复的 Id。
  "entityIdEpoch": "2026-01-01",

  "network": {
    // 单条消息最大字节数，默认 1048560（约 1 MB），≤ 0 时用默认值。对外、对内的消息都受它限制。
    // 客户端有自己的上限（Client.Start 的 maxMessageSize 参数），调大时两端要一起改。
    "maxMessageSize": 1048560
  },

  "session": {
    // 外网连接（TCP / KCP / WebSocket）超过这么久没收到任何数据（包括心跳）就断开，单位毫秒，默认 8000。
    // 客户端的心跳间隔要明显小于它。断点调试时可以调大，避免被踢下线。
    "idleTimeout": 8000,
    // 检测间隔，默认 5000。连接实际断开的时间在 idleTimeout ~ idleTimeout + idleInterval 之间。
    // 注意：这两项写 ≤ 0 是关闭检测，不是用默认值。服务器之间的连接不做检测。
    "idleInterval": 5000
  },

  "roaming": {
    // 一次传送（或绑定实体）最多等待多少毫秒，默认 10000，≤ 0 时用默认值。目标 Scene 加载数据慢时调大。
    "migrateTimeout": 10000,
    // 传送期间每条路由最多排队的包数，默认 256，≤ 0 时用默认值。
    // 超过这两项中任意一个上限，这条路由视为损坏。
    "maxPendingPackets": 256
  },

  // 服务发现：让其他进程从注册中心（如 Consul）查到 Scene 的地址，而不是只看配置表。
  // 刚开始学习可以先忽略、不用配置；这里只是为了把全部字段列出来，用法见 服务发现 一文。
  "discovery": {
    // 用 Host.AddSceneDiscovery 注册的服务发现名字，不区分大小写。为空或不写这一节时，只用配置表里的地址。
    // 命令行 --discovery 优先于这里。
    "provider": "my-registry",
    // 其他进程连接本进程 Scene 用的 IP，为空时用所在机器的 innerBindIP。
    // innerBindIP 是 0.0.0.0 或 :: 时必须填写，否则启动失败。
    "advertiseIP": "10.0.0.5",
    // 原样交给服务发现实现的参数，有哪些键由实现决定。键区分大小写。
    "options": { "address": "http://${REGISTRY_HOST}:8500" }
  },

  // ───── 游戏世界（区服），至少一个 ─────

  "worlds": [
    {
      "id": 1,        // ≥ 0 且唯一，World 是唯一允许为 0 的 Id
      "name": "S1",   // 不能为空
      // 可选。一个都不写时，这个 World 下所有 Scene 的 scene.World 为 null。
      "databases": [
        {
          "name": "game",      // 同一个 World 内唯一，代码里 scene.World.TryGetDatabase(name, ...) 用的就是它
          "type": "MongoDB",   // 目前只支持 MongoDB（不区分大小写，也可以写 mongo）
          // 不写或为空时不连接。连接失败只记一条错误日志，不会阻止启动。
          "connection": "${FANTASY_MONGO_URL}",
          // 默认库，scene.World.Database 返回它。一个 World 最多一个；都没标时取列表里第一个。
          "default": true
        }
      ]
    }
  ],

  // ───── 部署：机器 → 进程 → Scene，从属关系由嵌套位置决定 ─────

  "machines": [
    {
      "id": 1,                     // > 0 且唯一
      // 三个 IP 都必须是合法的 IPv4 / IPv6 地址，不能写域名。
      "outerIP": "203.0.113.10",   // 告诉客户端连哪里，通常是公网 IP 或负载均衡 IP
      "outerBindIP": "0.0.0.0",    // 对外监听时绑定的本机地址
      // 服务器之间通信时监听的地址，也是其他进程连接这台机器上 Scene 用的地址。
      // 多机部署时要写其他机器能访问到的内网 IP，不要写 0.0.0.0 或 127.0.0.1。
      "innerBindIP": "10.0.0.11",
      "processes": [
        {
          "id": 1,             // > 0，在整个配置里唯一。Release 模式下用 --pid 指定启动哪一个
          "startupGroup": 1,   // 可选，默认 0。--startupGroup 1 会启动所有组号为 1 的进程
          "scenes": [
            {
              "id": 1001,          // > 0，在整个配置里唯一，控制在 65535 以内。会编进实体 Id，上线后不要改
              "world": 1,          // 所属 World 的 id。只有一个 World 时可以省略，有多个时必须写
              "type": "Gate",      // 任意非空字符串，区分大小写。消息处理器、[Collectible] 都按它匹配
              "innerPort": 11001,  // 必填，1 ~ 65535，服务器之间通信用
              "startupOrder" : 1,	 // 启动顺序，数字小的先启动；不写默认是 0，相同时按书写的先后。
              // 可选，只有对客户端开放的 Scene 才写，protocol 和 port 要一起写。
              // protocol 可选 TCP / KCP / WebSocket / HTTP，区分大小写。一个 Scene 只能有一个 outer。
              "outer": { "protocol": "KCP", "port": 20001 }
            }
          ]
        }
      ]
    }
  ]
}
```

`discovery` 是服务发现的配置，入门阶段不用写，不写时只用配置表里的地址。需要接入注册中心时再看 [服务发现](../05-Advanced/01-SceneDiscovery.md)。

### Id 和端口

- **Scene Id 和进程 Id 只占 16 位**，要控制在 1 ~ 65535。配置校验不检查这个上限，超出的部分会溢出到 Id 的其他字段，造成 Id 冲突。
  ```text
  EntityId (long)    = 0(1) | Time(31) | SceneId(16) | Sequence(16)
  PeerId   (UInt128) = ProcessId(16) | SceneId(16) | Sequence(96)
  ```
- **端口**：同一台机器上，所有 Scene 的 `innerPort` 和 `outer.port` 合在一起不能重复，即使一个走 TCP、一个走 UDP（KCP）也不行。不同机器之间可以用相同的端口。
- **服务器之间**固定用 TCP 通信，同一进程内的 Scene 之间走本地通道。

`outer.protocol` 的选择：

| 协议 | 适用 |
|------|------|
| `TCP` | 通用，调试方便 |
| `KCP` | 基于 UDP 的低延迟可靠传输，适合实时对战 |
| `WebSocket` | WebGL、小游戏等只能用 WebSocket 的平台 |
| `HTTP` | Web API，见 [HTTP 服务](../03-Networking/07-Http.md) |

想同时提供 KCP 和 WebSocket 两种接入方式时，配两个 Gate Scene，各开一个端口。

### 环境变量

任何**字符串值**里的 `${NAME}` 都会在加载时替换成环境变量 `NAME` 的值。这样带密码的连接串就不用写进配置文件，配置文件也能放心提交到仓库。

```bash
export FANTASY_MONGO_URL='mongodb://user:p@ssw0rd@10.0.0.20:27017/'
dotnet MyGame.Server.dll -m Release -p 1
```

- 可以和普通文本拼接，例如 `"http://${HOST}:8500"`。环境变量的值原样替换进去，不需要转义。
- 数字字段（端口、Id）不能用 `${}`，注释里的 `${}` 不会被替换。
- **环境变量没有设置时启动失败**，也没有 `${NAME:-default}` 这种默认值写法。变量设为空字符串时替换成空串，对 `connection` 来说就等于不连接。

## 3. 多机多进程部署

两个区服、两台机器：机器 1 运行 Gate 和 Web，对公网开放；机器 2 运行 Map 和 Chat，只在内网通信。

```jsonc
{
  "$schema": "./Fantasy.schema.json",

  "worlds": [
    {
      "id": 1, "name": "S1",
      "databases": [
        { "name": "game", "type": "MongoDB", "connection": "${FANTASY_MONGO_S1}", "default": true },
        { "name": "log",  "type": "MongoDB", "connection": "${FANTASY_MONGO_LOG}" }
      ]
    },
    {
      "id": 2, "name": "S2",
      "databases": [ { "name": "game", "type": "MongoDB", "connection": "${FANTASY_MONGO_S2}" } ]
    }
  ],

  "machines": [
    {
      // 接入层：监听所有网卡，outerIP 写公网 IP，innerBindIP 写内网 IP。
      "id": 1, "outerIP": "203.0.113.10", "outerBindIP": "0.0.0.0", "innerBindIP": "10.0.0.11",
      "processes": [
        {
          "id": 1, "startupOrder" : 1, "startupGroup": 1,
          "scenes": [
            // 有两个 World，所以每个 Scene 都必须写 world。
            // Scene Id 按「区服 × 1000 + 序号」编排，一眼能看出归属，且都在 65535 以内。
            { "id": 1001, "world": 1, "type": "Gate", "startupOrder" : 1, "innerPort": 11001, "outer": { "protocol": "KCP",       "port": 20001 } },
            { "id": 1002, "world": 1, "type": "Gate", "startupOrder" : 2, "innerPort": 11002, "outer": { "protocol": "WebSocket", "port": 20002 } }
          ]
        },
        {
          "id": 2, "startupOrder" : 2, "startupGroup": 1,
          "scenes": [
            { "id": 2001, "world": 2, "type": "Gate", "startupOrder" : 1, "innerPort": 12001, "outer": { "protocol": "KCP",  "port": 20011 } },
            { "id": 1003, "world": 1, "type": "Web", "startupOrder" : 2, "innerPort": 12002, "outer": { "protocol": "HTTP", "port": 8080 } }
          ]
        }
      ]
    },
    {
      // 逻辑层：不对外开放，但 outerIP、outerBindIP 仍要填合法 IP。
      "id": 2, "outerIP": "10.0.0.12", "outerBindIP": "10.0.0.12", "innerBindIP": "10.0.0.12",
      "processes": [
        {
          "id": 3, "startupGroup": 2,
          "scenes": [
            // 11001 等端口和机器 1 重复了，不同机器之间允许。
            { "id": 1101, "world": 1, "type": "Map",  "innerPort": 11001 },
            { "id": 1102, "world": 1, "type": "Map",  "innerPort": 11002 },
            { "id": 1201, "world": 1, "type": "Chat", "innerPort": 11003 }
          ]
        },
        {
          "id": 4, "startupGroup": 2,
          "scenes": [
            { "id": 2101, "world": 2, "type": "Map",  "innerPort": 12001 },
            { "id": 2201, "world": 2, "type": "Chat", "innerPort": 12002 }
          ]
        }
      ]
    }
  ]
}
```

在各自的机器上启动，下面两种方式任选一种：

```bash
# 按启动组：一台机器一条命令
dotnet MyGame.Server.dll -g 1   # 机器 1
dotnet MyGame.Server.dll -g 2   # 机器 2

# 按进程：一个进程一条命令，适合一个容器跑一个进程
dotnet MyGame.Server.dll -m Release -p 1
dotnet MyGame.Server.dll -m Release -p 3
```

> **注意**：多机配置不能在本机用默认的 Develop 模式启动。Develop 模式会启动配置里所有机器上的所有进程，绑定其他机器的 IP 时会失败。命令行参数的完整说明见 [命令行参数与部署](02-CommandLine.md)。

## 4. 在代码里读取配置

启动后，配置通过静态类 `Fantasy.Config` 访问：`Config.Server` 是部署拓扑，`Config.Network`、`Config.Session`、`Config.Roaming`、`Config.Discovery` 对应各自的运行参数。

```csharp
using Fantasy;
using Fantasy.ConfigTable;

// 当前 Scene 自己的配置：Id、所在进程、所属 World、类型、端口。
SceneConfig self = scene.SceneConfig;

// 同一个 World 下所有 Map。PeerId 可以直接用来给它发内部消息，见 服务器间通信（PeerMessenger）。
foreach (var map in Config.Server.GetSceneBySceneType(self.WorldConfigId, "Map"))
{
    Log.Info($"Map {map.Id} PeerId={map.PeerId}");
}

// 要告诉客户端的 Gate 地址：SceneConfig 里只有端口，IP 要沿 Scene → 进程 → 机器 查出来。
// 用的是 outerIP（客户端看到的地址），不是 outerBindIP（监听绑定的地址）。
var process = Config.Server.GetProcess(self.ProcessConfigId);
var machine = Config.Server.GetMachine(process.MachineId);
var gateAddress = self.OuterPort == 0 ? null : $"{machine.OuterIP}:{self.OuterPort}";

// 运行参数
Log.Info($"空闲超时 {Config.Session.IdleTimeout} ms，服务发现：{(Config.Discovery.Enabled ? Config.Discovery.Provider : "仅配置表")}");
```

`Config.Server` 的其他查询方法：`GetScene` / `TryGetScene`、`GetScenes`、`GetSceneByWorld`、`GetSceneByProcessId`、`GetMachine(s)`、`GetProcess(es)`、`TryGetProcess(startupGroup)`、`GetWorldConfig` / `GetWorlds`。按 Id 取单个对象的 `Get` 方法找不到时抛 `KeyNotFoundException`，不确定是否存在时用对应的 `TryGet` 版本。

## 5. 启动报错

配置解析或校验失败时抛 `JsonException`，服务器不会启动。错误信息里方括号中的是对象的 **Id**，不是数组下标，例如 `scenes[2]` 指 Id 为 2 的 Scene。只有环境变量相关的报错用的是数组下标。

| 错误信息（节选） | 原因 |
|------------------|------|
| `scenes[2].world is required when there is more than one world` | 有多个 World 时，Scene 没写 `world`。没写 `worlds` 时也会报这条，先确认 `worlds` 存在 |
| `scenes contains duplicate id 3` | Scene Id 重复，在不同进程里也不行 |
| `scenes[2].innerPort 10001 conflicts on machine 1` | 同一台机器上端口冲突 |
| `scenes[2].innerPort must be between 1 and 65535` | 没写 `innerPort`，或者超出范围 |
| `scenes[2].outer needs both protocol and port` | `outer` 只写了 `protocol` 和 `port` 中的一个 |
| `scenes[2].outer.protocol must be TCP, KCP, WebSocket or HTTP` | 协议名拼错（区分大小写） |
| `machines[1].innerBindIP must be a valid IP address` | IP 写成了域名或格式不对 |
| `... refers to the environment variable 'X', which is not set` | 没有设置环境变量 `X` |
| `Scene discovery '...' is not registered` | `provider` 或 `--discovery` 指定的服务发现没有注册 |

启动日志里的 `Topology`、`Discovery`、`Limits` 三行是实际生效的配置，用来确认改动有没有生效。

> 加载器还接受一种给工具生成用的平铺写法（根节点下写一个 `server` 对象），手写配置不要用。两种写法不能混在一个文件里。

## 相关文档

- [命令行参数与部署](02-CommandLine.md)
- [数据库（MongoDB）](05-Database.md)
- [Session 与客户端通信](../03-Networking/03-Session.md)：客户端心跳和服务器的空闲检测
- [服务器间通信（PeerMessenger）](../03-Networking/05-InnerMessaging.md)
- [漫游（Roaming）与传送（Terminus）](../03-Networking/06-Roaming.md)
- [服务发现](../05-Advanced/01-SceneDiscovery.md)
