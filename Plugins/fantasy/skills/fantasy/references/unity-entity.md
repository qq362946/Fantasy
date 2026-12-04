<!-- 由 Docs/04-CoreSystems/08-UnityEntity.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# Unity 客户端的实体系统

> **这一篇可以跳过。** 实体系统是一个单独的、可选的 Unity 包 `com.fantasy.next.unity.entitas`，不装它不影响连接服务器和收发消息。想在 Unity 里用和服务器同一套"实体 + 组件 + 系统"的方式组织客户端逻辑时再看。

这个包把服务器的 [Entity 实体与组件](entity.md) 搬到了 Unity：实体只放数据，组件也是实体，Awake、Update、Destroy 等逻辑写在单独的**系统**类里，由源码生成器在编译期注册，运行时不用反射，IL2CPP 下可以直接用。

它和网络无关：**不需要服务器，也不需要调用 `Client.Start()`**。包里没有网络、数据库、序列化相关的东西，只有实体系统本身。

## 1. 安装

实体包依赖 Unity 客户端包 `com.fantasy.next.unity`（用它的对象池、日志等基础设施），先按 [通过包管理器安装 · Unity 客户端](install-package.md#unity-客户端) 装好它，再装实体包：

- **包管理器**：**Window → Package Manager → + → Add package by name...**，Name 填 `com.fantasy.next.unity.entitas`。已经为 `com.fantasy.next.unity` 添加过的 OpenUPM 注册表对它同样有效，不用再加。
- **源码**：在 `Packages/manifest.json` 的 `dependencies` 里用本地路径引用，写法和 [通过源码安装 · Unity 项目](install-source.md#3-unity-项目) 一样：

  ```json
  "com.fantasy.next.unity.entitas": "file:../../FantasyNext/Packages/Client/Unity.Entitas"
  ```

装好后，对**放实体和系统代码的程序集**做两件事：

1. 在它的 `.asmdef` 的 **Assembly Definition References** 里加上 `Fantasy-Next.Unity.Entitas`。
2. 让它定义 `FANTASY` 编译符号，源码生成器只处理定义了这个符号的程序集。已经在 **Fantasy → 程序集注册** 里登记过的程序集已经有了，不用再做；没登记过的，在 `.asmdef` 旁边放一个 `csc.rsp`，内容是 `-define:FANTASY`。

> **注意**：没有 `FANTASY` 时不会报错，只是生成器不工作：系统永远不执行，按 `Type` 创建实体会抛 `... is not a registered Entity type ...`。

## 2. 定义实体和系统

```csharp
using Fantasy.Entitas;

namespace MyGame // Unity 是 C# 9：命名空间要写成大括号形式
{
    // 实体只放数据：继承 Entity 就行，实体类本身不用标特性，生成器会自动发现。
    // 要求：不是抽象类或泛型类、有 public 无参构造函数、不嵌套在 private 类或泛型类里。
    public sealed class Hero : Entity
    {
        public string Name;
        public int Level;
    }

    public sealed class MoveComponent : Entity
    {
        public float Position;
        public float Velocity;
    }

    // 逻辑写在系统里。系统类必须标 [Entity] 才会被注册；没标的不报错，只是永远不执行。
    [Entity]
    public sealed class HeroAwakeSystem : AwakeSystem<Hero>
    {
        protected override void Awake(Hero self)
        {
            self.Name = "无名";
            self.Level = 1;
        }
    }

    [Entity]
    public sealed class MoveComponentUpdateSystem : UpdateSystem<MoveComponent>
    {
        protected override void Update(MoveComponent self)
        {
            self.Position += self.Velocity * UnityEngine.Time.deltaTime;
        }
    }

    [Entity]
    public sealed class HeroDestroySystem : DestroySystem<Hero>
    {
        // 实体默认来自对象池，销毁后实例会被复用：在这里把字段恢复成初始值。
        protected override void Destroy(Hero self)
        {
            self.Name = null;
            self.Level = 0;
        }
    }
}
```

不需要写任何初始化代码：生成器为程序集生成一个注册器，进入播放模式（或程序启动）时自动登记。例外见 [第 8 节](#8-启动之后才加载的程序集)。

## 3. Scene

每个实体都属于一个 `Scene`。客户端的 Scene **只是实体的根**，里面没有网络、定时器等其他东西，和服务器上按配置启动的 Scene 不是一回事，也和 Unity 自己的场景（`UnityEngine.SceneManagement.Scene`）无关。

```csharp
using Fantasy;
using Fantasy.Entitas;

var scene = Scene.Create();          // 可以随意创建多个，比如一个放大厅、一个放战斗；它们互不影响
var hero = Entity.Create<Hero>(scene);

scene.Dispose();                     // 销毁 Scene 和它下面的全部实体（DestroySystem 照常执行）
```

- Scene 自己也可以挂组件，适合放全局只有一份的东西：`scene.AddComponent<T>()`、`scene.GetComponent<T>()`。组件里用 `GetHost<Scene>()` 拿到它所挂的 Scene。
- `scene.GetEntity(runtimeId)` / `scene.GetEntity<T>(runtimeId)` 按 `RuntimeId` 找回这个 Scene 下的实体，没有时返回 `null`。
- 在已经销毁的 Scene 里创建实体会抛 `InvalidOperationException`。
- 同时引用了 `UnityEngine.SceneManagement` 时 `Scene` 会有歧义，写全名 `Fantasy.Scene`。

## 4. 创建、组件与销毁

写法和服务器一样，完整说明见 [Entity 实体与组件](entity.md) 的第 2、3、5 节，这里只列常用的：

```csharp
// 创建
var hero  = Entity.Create<Hero>(scene);                 // Id 自动生成
var hero2 = Entity.Create<Hero>(scene, 10001);          // 指定 Id（比如服务器下发的角色 Id），框架不检查是否重复
var hero3 = Entity.Create(scene, typeof(Hero));         // 按运行时类型创建（比如类型来自配置表），不走反射
var keep  = Entity.Create<Hero>(scene, isPool: false);  // 默认从对象池取、销毁后还回池；传 false 就直接 new

// 组件也是实体，挂在父实体上
var move = hero.AddComponent<MoveComponent>();          // 同类型已存在时记一条错误日志并返回 null
hero.GetComponent<MoveComponent>();                     // 没有时返回 null
hero.GetOrAddComponent<MoveComponent>();                // 不确定有没有时用它
hero.HasComponent<MoveComponent>();
move.GetParent<Hero>();                                 // 从组件拿到父实体
hero.RemoveComponent<MoveComponent>();                  // 默认销毁组件；isDispose: false 只取下来，组件仍然存活

// 把已有的实体换到另一个父实体上：自动从原来的父实体取下来，不销毁重建
hero2.AddComponent(move);

// 销毁：组件先销毁，再执行自己的 DestroySystem，最后回对象池
hero.Dispose();
```

- **Id 与 RuntimeId**：`Id` 是业务上标识实体用的，可以自己指定；普通组件和父实体共用同一个 `Id`。`RuntimeId` 每次创建都不同，销毁后变成 0，`IsDisposed` 就是判断它是不是 0。
- **同类型多个组件**：让组件实现 `IMultiComponent`，它们各有自己的 `Id`，用 `GetComponent<T>(id)`、`RemoveComponent<T>(id)`、`MultiComponents` 访问。
- **保存对别的实体的引用用 `EntityReference<T>`**，不要直接存实体：实体销毁后引用自动失效，取出来是 `null`，不会拿到一个已经被对象池复用的实例。

  ```csharp
  public sealed class TargetComponent : Entity
  {
      public EntityReference<Hero> Target;
  }

  target.Target = enemy;        // 实体可以直接赋给它
  Hero current = target.Target; // 也可以直接当实体用；enemy 销毁后这里是 null
  ```

## 5. 生命周期系统

| 基类 | 执行时机 |
|------|----------|
| `AwakeSystem<T>` | 创建完成后执行一次。作为组件时，执行时已经挂到父实体上，`Parent` 可用 |
| `UpdateSystem<T>` | 每帧一次，对应 Unity 的 `Update` |
| `LateUpdateSystem<T>` | 每帧在全部 Update 之后一次，对应 Unity 的 `LateUpdate` |
| `FixedUpdateSystem<T>` | 按固定时间步长执行，对应 Unity 的 `FixedUpdate`，一帧里可能执行零次或多次 |
| `DestroySystem<T>` | 销毁时一次，子组件先于父实体。此时 `IsDisposed` 已经为 true，但 `Scene`、`Id`、`Parent` 还能读 |

规则：

- 系统只对类型**完全等于** `T` 的实体生效，不会作用到它的子类。
- 一个实体类型的同一种系统只写一个。
- 系统里抛异常只记日志，不影响实体本身和其他实体。
- 只有**创建时**这个类型有对应系统的实体才会登记到 Update / LateUpdate / FixedUpdate；执行过程中新建的实体从下一次开始执行。
- 实体销毁后不再执行任何系统；用 `RemoveComponent(..., isDispose: false)` 取下来的组件没有销毁，仍然会执行。

**谁来驱动**：第一次 `Scene.Create()` 时，包会自动创建一个 `DontDestroyOnLoad` 的 `[Fantasy.Entitas]` 物体，在它的 `Update` / `LateUpdate` / `FixedUpdate` 里驱动全部 Scene，不用自己调用，切换 Unity 场景不受影响。退出播放模式或这个物体被销毁时，全部 Scene 会被销毁。

编辑器模式下（比如 EditMode 测试）没有这个物体，需要自己调用 `scene.Update()`、`scene.LateUpdate()`、`scene.FixedUpdate()`。

## 6. 对象池

实体默认从对象池创建，销毁后实例会被下一次创建复用，并且**不会清空你自己的字段**：

- 在 `DestroySystem` 里把字段恢复成初始值（见第 2 节的例子）。
- 销毁之后不要再使用旧的变量；需要跨帧持有时用 `EntityReference<T>`。
- 确实不想进对象池的实体，创建时传 `isPool: false`。

## 7. 运行时面板

播放时在 **Hierarchy** 里选中 `[Fantasy.Entitas]` 物体，**Inspector** 里能看到当前有多少个 Scene、每个 Scene 下有多少实体（包含组件）；展开某个 Scene 可以看到各类型的数量，可以按类型名筛选。面板只在编辑器里有，不会打进包里。

排查"实体没销毁干净""某种实体越来越多"这类问题时先看它。

## 8. 启动之后才加载的程序集

生成的注册器靠 Unity 的 `RuntimeInitializeOnLoadMethod` 自动登记，这只对启动时已经加载的程序集有效。**启动之后才加载的程序集（比如 HybridCLR 热更）要手动登记一次**：

```csharp
// 类名是 <程序集名>_EntitySystemRegistrar，程序集名里的 . 和 - 换成 _，命名空间是 Fantasy.Generated。
// 比如程序集 MyGame.Hotfix：
Fantasy.Generated.MyGame_Hotfix_EntitySystemRegistrar.Register();

// 卸载程序集之前
Fantasy.Generated.MyGame_Hotfix_EntitySystemRegistrar.Unregister();
```

重复登记没有影响。同一个程序集重新登记时，已经在执行 Update 的实体会换成新版本里的系统。

`.asmdef` 勾了 **No Engine References** 的程序集也不会自动登记（生成的代码没法引用 `UnityEngine` 的特性），同样手动调用 `Register()`。

## 9. 和服务器实体系统的区别

实体、组件、系统的写法一致，下面这些不一样：

| | 服务器 | Unity 实体包 |
|---|--------|-------------|
| 运行时 Id | `PeerId`，也可以写 `RuntimeId`（同一个值，`UInt128`） | `RuntimeId`（`long`），没有 `PeerId` |
| Scene | 按 `Fantasy.jsonc` 启动，一个 Scene 一条线程，带网络、定时器等 | `Scene.Create()` 随意创建，只是实体的根，全部在主线程 |
| `[Entity]` | 可以带 Scene 类型：`[Entity("Map")]` | 不带参数，对所有 Scene 生效 |
| 每帧系统 | `UpdateSystem` | `UpdateSystem`、`LateUpdateSystem`、`FixedUpdateSystem` |
| 序列化、数据库、传送 | `[EntitySerialize]`、`DeserializeSystem`、`TransferOutSystem` / `TransferInSystem` | 没有 |
| 可以挂组件的对象 | Scene、Session | 只有 Scene |
| 注册 | `*_AssemblyInitializer().Initialize()` | 自动；启动后加载的程序集手动 `Register()` |

所以服务器的实体代码不能整份原样搬到客户端，但只用到两边都有的部分的代码可以共用：实体和组件的定义、`AwakeSystem` / `UpdateSystem` / `DestroySystem`、组件操作、`EntityReference`。共用时注意三点：

- 运行时 Id 一律写 `RuntimeId`，并且用 `var` 接（服务器是 `UInt128`，Unity 是 `long`）。
- 语法按 Unity 的 C# 9 写（大括号形式的命名空间等）。
- `[Entity]` 不带参数；不要用上表里只有一边有的东西。

## 常见问题

**系统不执行。** 依次检查：系统类有没有标 `[Entity]`；程序集有没有定义 `FANTASY`、有没有引用 `Fantasy-Next.Unity.Entitas`；系统的 `T` 是不是实体的确切类型（不是基类）；是不是启动后才加载的程序集（见第 8 节）。

**按 `Type` 创建时抛 `... is not a registered Entity type ...`。** 这个类型不满足第 2 节里的要求，或者它所在的程序集没有生成注册代码（同上）。

**`AddComponent` 返回了 `null`。** 同类型的组件已经存在，Console 里有一条错误日志。要挂多个时实现 `IMultiComponent`，不确定有没有时用 `GetOrAddComponent`。

## 相关文档

- [Entity 实体与组件](entity.md)：服务器的实体系统，API 的完整说明。
- [对象池与内存](object-pool.md)：实体用的对象池。
- [启动 Unity 客户端](startup-unity.md)：连接服务器，和实体系统互相独立。
- 完整的例子见 `Demo/Unity/Client`：`Assets/Scripts/EntityExamples.cs` 是九个带说明的用法例子，打开场景 `Assets/Scenes/EntityExamples` 进入播放模式可以逐个运行；`Assets/Tests` 下有对应的 EditMode 和 PlayMode 测试。
