---
name: fantasy-unity
description: 在 Unity 项目里接入和使用 Fantasy 客户端（com.fantasy.next.unity）：通过 OpenUPM 安装、给程序集登记 Fantasy、Client.Start 与 Session.Connect、主线程规则、处理服务器推送、把协议导出到 Unity、WebGL、断线重连，以及可选的实体系统包（com.fantasy.next.unity.entitas：Scene.Create、Entity、组件、AwakeSystem / UpdateSystem / LateUpdateSystem / FixedUpdateSystem / DestroySystem）。只要是 Unity 工程（有 Assets/、Packages/manifest.json、.asmdef、MonoBehaviour）并且涉及 Fantasy 或连接 Fantasy 服务器，就使用这个 skill，例如“Unity 里怎么连服务器”“Unity 收不到推送”“把协议导出到 Unity”“Unity WebGL 连不上”“Unity 里用实体和组件”“实体的 Update 系统不执行”“用 Fantasy 在 Unity 里实现 XX”，用户说 Fantasy、fantasy、Fantasy-Next 都算。服务器端的开发用 fantasy。
---

# Unity 客户端

Unity 客户端是框架 .NET 客户端的 Unity 版本，收发消息的写法一样，不同的是启动方式、线程和程序集注册。规则的来龙去脉见 fantasy skill，本文引用的文档都在 `../fantasy/references/` 下（Unity 相关的主要是 `startup-unity.md`、`install-package.md`、`session.md`，实体系统是 `unity-entity.md`）。

## Unity 和 .NET 客户端的关键区别

- **所有 Fantasy 的调用都只能在 Unity 主线程。**`Session.Connect`、发消息、`Client.Start` 都不能放进 `Task.Run` 或其他线程；编辑器和 Development Build 里会直接抛 `InvalidOperationException`，正式包里不检查但同样不安全。`await` 之后、推送处理器、`Disconnected` 回调、计时器都回到主线程执行，可以直接操作 GameObject。
- **不用手动调用 `*_AssemblyInitializer().Initialize()`。**程序集在菜单 **Fantasy → 程序集注册** 里登记后，`Client.Start()` 会自动初始化它们。
- **Unity 用的是 C# 9**：命名空间要写成 `namespace Xxx { }` 的大括号形式，不能用 `namespace Xxx;`，也不能用 C# 10 以后的语法（全局 using、record struct 等）。
- `Session.CloseAll()` 是同步方法，不能 `await`；没有 `Client.Run` 和 `CloseAsync`，关闭用 `Client.Close()`。
- 客户端的定时器只有 `Client.TimerScheduler.OnceTimer / RepeatedTimer / Remove`，没有 `WaitAsync`。

## 1. 安装

先检查：Unity 版本不低于 2022.3.62f1（看 `ProjectSettings/ProjectVersion.txt`），`Packages/manifest.json` 里是不是已经有 `com.fantasy.next.unity`。

在 `Packages/manifest.json` 里**追加**（已有 `scopedRegistries` 或 `dependencies` 时只加条目，不要覆盖原有内容）：

```json
{
  "scopedRegistries": [
    {
      "name": "package.openupm.com",
      "url": "https://package.openupm.com",
      "scopes": ["com.fantasy.next.unity"]
    }
  ]
}
```

回到 Unity 会自动导入，依赖 `com.unity.nuget.newtonsoft-json` 也会一起装上。完成后菜单栏出现 **Fantasy → 程序集注册**。要用源码引用时照 `install-source.md` 做。

## 2. 登记程序集

用到 Fantasy 的代码要放在有 `.asmdef` 的程序集里：

1. 在这个 `.asmdef` 的 **Assembly Definition References** 里加上 `Fantasy-Next.Unity`。这一步可以直接改 `.asmdef` 文件的 `references` 数组。
2. **打开 Fantasy → 程序集注册，打开这个程序集的开关。这一步要用户在 Unity 编辑器里点**：窗口会写入 `csc.rsp`（`-define:FANTASY`）、`Assets/Fantasy/Resources/FantasySettings.asset` 和防 IL2CPP 裁剪的 `Assets/Fantasy/link.xml`。这三个文件都要提交到版本库，不要手动伪造它们的内容。

卡片是绿色表示已注册；黄色表示还在等编译生成注册代码；已登记但找不到（改名、删除、打包被裁剪）的程序集，`Client.Start()` 时会在 Console 报错，提示回这个窗口检查。

## 3. 启动和连接

```csharp
using Fantasy;
using Fantasy.Network;
using UnityEngine;

namespace MyGame // C# 9：大括号形式
{
    public sealed class GameEntry : MonoBehaviour
    {
        private async void Start() // MonoBehaviour 的入口用 async void 是允许的；业务方法用 async FTask
        {
            // 只能调用一次，放在只会执行一次的地方。会创建一个 DontDestroyOnLoad 的 [Fantasy] 对象驱动网络和计时器。
            Client.Start();

            // 会先等程序集初始化完成，初始化的异常也从这里抛出。协议和地址要与服务器 Gate 的 outer 一致。
            // 连不上会在超时（默认 5 秒）后抛异常，要 try/catch 并提示玩家。
            var session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);

            session.Disconnected += (s, reason) =>
            {
                // 断开后这个 Session 不能再用：重连就是重新 Session.Connect 得到一个新的，事件要重新订阅
                Debug.Log($"已断开：{reason}");
            };
        }
    }
}
```

退出播放模式、退出程序或 `[Fantasy]` 对象被销毁时，客户端自动关闭。回到登录界面重新连接这类场景，先 `Client.Close()`，再 `Client.Start()`。

## 4. 协议

协议导出到**已登记的程序集**的目录里，比如 `Assets/Scripts/Generate/NetworkProtocol`：

```bash
# 在项目的导出命令里加一个客户端目标（c = 客户端，只导出 Outer，并生成 Session 扩展方法）
-o c:cs=<Unity 工程>/Assets/Scripts/Generate/NetworkProtocol
```

导出目录如果不在已登记的程序集下，这些协议类和处理器都不会被注册，收发都会出问题。新增消息的完整流程用 fantasy-add-message。

发消息和 .NET 客户端一样，用生成的扩展方法：`using var response = await session.C2G_LoginRequest("hero");`，检查 `response.ErrorCode`。

## 5. 处理服务器推送

```csharp
using Fantasy.Network;
using Fantasy.Tasks;

namespace MyGame
{
    [Message] // 客户端只能写无参的 [Message]
    public sealed class G2C_KickHandler : Message<G2C_Kick>
    {
        protected override async FTask Run(Session session, G2C_Kick message)
        {
            // 在主线程执行，可以直接调用 Unity API。只拷需要的字段，不要保存 message 本身（它会回到对象池）
            UnityEngine.Debug.Log($"被踢下线：{message.Reason}");
            await FTask.CompletedTask;
        }
    }
}
```

推给客户端的消息名必须以 `X2C_` 开头。处理器放在已登记的程序集里。

只在某个界面打开时才关心的推送，不用写处理器类，用 `session.On<T>` 跟着界面的生命周期注册和注销：

```csharp
public sealed class MailPanel : MonoBehaviour
{
    public Session Session; // 登录成功后由外部赋值

    private void OnEnable() => Session.On<G2C_NewMail>(OnNewMail);

    // Session 已经断开时调用 Off 也是安全的；Session 释放时监听会自动清空
    private void OnDisable() => Session.Off<G2C_NewMail>(OnNewMail);

    private void OnNewMail(Session session, G2C_NewMail message)
    {
        // 主线程执行。同步回调，返回后 message 就回收，不要保存它
        Debug.Log($"新邮件：{message.Title}");
    }
}
```

- `On` / `Off` 只能在主线程调用；泛型参数要写出来；用 lambda 时要把委托存进变量才能 `Off`。
- 监听只对这个 Session 生效，**断线重连得到新 Session 后要重新注册**；`Message<T>` 处理器不受重连影响。
- 同一条消息两种方式都有时，先执行处理器，`Run` 结束后再通知监听者。
- 收到既没有处理器也没有监听的推送，只记一条 `Found Unhandled Message` 警告，不断开连接。
- 要统一打印所有收发消息的日志，订阅静态事件 `Session.MessageSending` / `Session.MessageReceived`（`Action<Session, IMessage>`），不要自己包一层 `Send` / `Call` 或给每条消息写处理器；不订阅没有开销。
- 两种方式怎么选、完整规则见 `client-message.md`（统一监听在第 8 节）。

## 6. WebGL

WebGL 只能用 **WebSocket**：服务器 Gate 的 `outer.protocol` 改成 `"WebSocket"`，客户端 `Session.Connect` 用 `NetworkProtocolType.WebSocket`。页面是 https 时要用 `wss://`，一般经 Nginx 等反向代理终止 TLS，地址写完整的 `"wss://game.example.com/ws"`。

## 7. 实体系统（可选）

用实体、组件、系统组织客户端逻辑时用单独的包 `com.fantasy.next.unity.entitas`。它和网络无关：**不需要服务器，也不需要 `Client.Start()`**。动手前先读 `unity-entity.md`，下面是最容易写错的地方。

**安装**：先有 `com.fantasy.next.unity`，再在 `Packages/manifest.json` 的 `dependencies` 里加 `com.fantasy.next.unity.entitas`（OpenUPM 的注册表不用另加；源码引用时路径是 `Packages/Client/Unity.Entitas`）。放实体和系统的程序集要：`.asmdef` 的 `references` 里加 `Fantasy-Next.Unity.Entitas`；定义 `FANTASY`（在程序集注册窗口登记过的已经有了，否则在 `.asmdef` 旁边放内容为 `-define:FANTASY` 的 `csc.rsp`）。

```csharp
using Fantasy;
using Fantasy.Entitas;

namespace MyGame
{
    public sealed class Hero : Entity { public int Level; }             // 实体类不标特性
    public sealed class MoveComponent : Entity { public float Position, Velocity; }

    [Entity] // 系统类必须标，不带参数
    public sealed class HeroAwakeSystem : AwakeSystem<Hero>
    {
        protected override void Awake(Hero self) => self.Level = 1;
    }

    [Entity]
    public sealed class MoveComponentUpdateSystem : UpdateSystem<MoveComponent>
    {
        protected override void Update(MoveComponent self) => self.Position += self.Velocity * UnityEngine.Time.deltaTime;
    }

    [Entity]
    public sealed class HeroDestroySystem : DestroySystem<Hero>
    {
        protected override void Destroy(Hero self) => self.Level = 0; // 对象池会复用实例，在这里清字段
    }
}

// 使用：不需要任何初始化代码
var scene = Scene.Create();                    // 只是实体的根，可以创建多个；scene.Dispose() 销毁它下面的全部实体
var hero = Entity.Create<Hero>(scene);
hero.AddComponent<MoveComponent>().Velocity = 2;
```

**和服务器实体系统不一样的地方**（照服务器的写法会编译不过或不工作）：

- 运行时 Id 是 `RuntimeId`（`long`），没有 `PeerId`。服务器的实体和 Scene 上也有 `RuntimeId`（就是 `PeerId`，`UInt128`），所以要两端共用的实体代码写 `RuntimeId` 并用 `var` 接。
- `Scene` 用 `Scene.Create()` 创建，不来自配置，上面没有 `TimerScheduler`、`PeerMessenger` 等；同时 `using UnityEngine.SceneManagement` 时写全名 `Fantasy.Scene`。
- `[Entity]` 不带 Scene 类型参数。
- 没有 `[EntitySerialize]`、`DeserializeSystem`、`TransferOutSystem` / `TransferInSystem`；多了 `LateUpdateSystem<T>` 和 `FixedUpdateSystem<T>`。
- 没有 `*_AssemblyInitializer` 这一步：生成的 `Fantasy.Generated.<程序集名>_EntitySystemRegistrar` 在启动时自动登记。只有启动后才加载的程序集（HybridCLR 热更）和勾了 No Engine References 的程序集要手动调用它的 `Register()`。

**其他规则**：

- 系统只对类型完全等于 `T` 的实体生效，不作用到子类；同类型组件只能挂一个，重复 `AddComponent` 记错误日志并返回 `null`，要多个就实现 `IMultiComponent`。
- Update / LateUpdate / FixedUpdate 由自动创建的 `[Fantasy.Entitas]` 物体驱动，不要自己每帧调用；只有编辑器模式（EditMode 测试）下要手动调 `scene.Update()` 等。
- 销毁后的实体回对象池，不要再用旧变量；跨帧持有用 `EntityReference<T>`。
- 系统不执行时依次查：`[Entity]`、`FANTASY`、`.asmdef` 引用、`T` 是不是确切类型。播放时选中 `[Fantasy.Entitas]` 物体，Inspector 里能看到各 Scene 的实体数量。

## 8. 验证

1. 先启动服务器，再在 Unity 里点 **Play**。
2. Console 里能看到连接成功的日志；播放时选中 Hierarchy 里的 `[Fantasy]` 对象，Inspector 的“已注册程序集”里能看到你的程序集。
3. 连接成功却收不到消息：多半是程序集没登记成功，或者协议导出到了没登记的目录。

交付时告诉用户：哪些步骤要在 Unity 编辑器里手动完成（登记程序集、点 Play 验证），哪些文件需要提交（`csc.rsp`、`FantasySettings.asset`、`link.xml`、`.asmdef`、`manifest.json`）。
