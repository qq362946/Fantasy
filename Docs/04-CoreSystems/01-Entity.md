# Entity 实体与组件

> **这一篇可以跳过。** Entity 只是框架提供的一种组织业务数据的方式，**不是使用框架的前提**。消息处理器、Scene、Session、服务器间通信、定时器、事件都不依赖它，业务数据用你自己的普通 C# 类保存完全可以。
>
> 只有下面这些功能建立在 Entity 上，用到时再回来看：
>
> - 在 Scene 或 Session 上挂组件：`AddComponent` 只接受 Entity；
> - [数据库（MongoDB）](../02-Server/05-Database.md)：`Save`、`Query` 的参数和返回值都是 Entity；
> - [漫游与传送](../03-Networking/06-Roaming.md)：Terminus 传送的是实体和它的组件。
>
> 本文讲的是服务器包 `Fantasy-Next.Server` 里的实体系统。.NET 客户端没有实体系统；Unity 客户端有一个单独的可选包，写法相同但没有序列化、数据库和传送，见 [Unity 客户端的实体系统](08-UnityEntity.md)。

实体系统的思路：实体只放数据，组件也是实体，挂在父实体下面形成一棵树；Awake、Update、Destroy 等逻辑写在单独的**系统**类里，由源码生成器在编译期注册，运行时不用反射。每个实体属于一个 Scene，在这个 Scene 的线程上创建、更新、销毁，不用加锁。

## 1. 定义实体

```csharp
using Fantasy.Entitas;

namespace MyGame.Model; // 命名空间里不要有叫 System 的一段（如 MyGame.System），MemoryPack 生成的代码会解析错，编译报 CS0234

// 继承 Entity、只写字段就行，实体类本身不用标特性，生成器会自动发现。
// 要求：不是抽象类或泛型类、有 public 无参构造函数、不嵌套在 private 类里。
// 不满足时，按 Type 创建它会抛 InvalidOperationException："... is not a registered Entity type ..."。
public sealed class Player : Entity
{
    public string Name;
    public int Level;
}
```

## 2. 创建与销毁

```csharp
// 创建一个根实体（没有父实体）。创建完成后已经登记到 Scene 的实体表，并且执行过 Awake。
var player  = Entity.Create<Player>(scene);             // Id 由 Scene 生成
var player2 = Entity.Create<Player>(scene, accountId);  // 指定 Id，框架不检查是否重复，业务上自己保证唯一
var player3 = Entity.Create(scene, typeof(Player));     // 按运行时类型创建
var temp    = Entity.Create<Player>(scene, isPool: false); // 默认从对象池取、销毁后还回池；传 false 就直接 new

// 常用属性：Scene、Id、PeerId、Parent、IsDisposed。销毁后 Scene 为 null，Id、PeerId 为 0。
player.Dispose();
// 销毁顺序：标记为已销毁 → 先销毁所有子组件 → 执行自己的 Destroy 系统（这时 Scene、Id、Parent 还能读）
//         → 从父实体和 Scene 的实体表里移除 → 还回对象池。
// 重复调用 Dispose 直接返回；Destroy 系统抛异常只记日志，实体照样销毁干净。
```

对象池复用的是**同一个 C# 实例**，框架只重置 `Id`、`PeerId`、`Scene`、`Parent` 和组件表，**不会清空你自己的字段**：

```csharp
public sealed class BattleRecord : Entity
{
    public int Damage;
    public List<int> Targets = new();

    // 在这里重置字段（写在 Destroy 系统里也可以）。
    public override void Dispose()
    {
        if (IsDisposed) return; // 先判断，避免重复调用时重复清理

        Damage = 0;
        Targets.Clear();
        base.Dispose();         // 最后调用
    }
}
```

## 3. 组件

组件就是挂在另一个实体下面的实体，任何实体都可以当组件。

```csharp
public sealed class BagComponent : Entity
{
    public int Capacity;
}

// 普通组件和父实体共用同一个 Id，同一个父实体下每种类型只能有一个（按确切类型区分，不看基类）。
var bag = player.AddComponent<BagComponent>();     // 已经有同类型组件时记录错误并返回 null，不会抛异常
bag     = player.GetComponent<BagComponent>();     // 没有时返回 null
bag     = player.GetOrAddComponent<BagComponent>();
bool has = player.HasComponent<BagComponent>();

player.RemoveComponent<BagComponent>();                    // 移除并销毁
player.RemoveComponent<BagComponent>(isDispose: false);    // 只取下来，不销毁，不执行 Destroy

otherPlayer.AddComponent(bag); // 把已有的实体挂过来：会先从原来的父实体上移走，不会再执行 Awake。
                               // 跨 Scene、会成环、目标上已有同类型组件时返回 false，实体保持原样。

var owner = bag.GetParent<Player>(); // 父实体，类型不符时返回 null

// 遍历 player.Components 时不要增删组件，需要的话先复制成列表。
```

同一个父实体下要挂多个同类型的组件（比如背包里的道具），让它实现 `IMultiComponent`。多实例组件**每个都有自己的 Id**，按 Id 查找和移除：

```csharp
public sealed class Item : Entity, IMultiComponent
{
    public int ConfigId;
}

var sword = bag.AddComponent<Item>();         // 每次都创建新的，Id 各不相同
var found = bag.GetComponent<Item>(sword.Id); // 按 Id 查找
bag.RemoveComponent<Item>(sword.Id);          // 按 Id 移除并销毁

foreach (var entity in bag.MultiComponents) { /* 遍历所有多实例组件 */ }

// 注意：无参的 GetComponent<T>()、HasComponent<T>()、RemoveComponent<T>() 只查普通组件，对多实例组件无效；
// GetOrAddComponent<T>() 对多实例组件每次都会新建。
```

### 挂在 Scene 和 Session 上

`Scene` 和 `Session` 本身不是实体，但可以用同样的方法挂组件，适合保存按 Scene、按连接区分的状态。组件随 Scene 关闭、Session 断开一起销毁。

```csharp
scene.AddComponent<MapState>();               // 按 Scene 保存的状态

var state = session.GetOrAddComponent<DemoState>(); // 按连接保存的状态
if (state == null)
{
    // Session 已经断开销毁时，挂组件不抛异常，记录错误后返回 null。
    // await 之后连接可能已经断开，所以要判空。
    return;
}

// 在组件里拿到它直接挂着的 Scene / Session。不是直接挂在上面的组件返回 null。
var host = state.GetHost<Session>();
```

## 4. Id 与 PeerId

每个实体有两个 Id：`Id` 是 `long`（恒为正数，方便发给客户端），`PeerId` 是 `UInt128`（只在服务器内部使用）：

| | `Id` | `PeerId` |
|---|---|---|
| 用途 | 业务主键，保存到数据库 | 运行时在 Scene 里查找实体、判断引用是否失效 |
| 组成 | 符号位(1) + 时间(31，秒) + SceneId(16) + 序号(16) | ProcessId(16) + SceneId(16) + 序号(96) |
| 唯一性 | 普通组件和父实体共用 | 永不重复，对象池复用后也会重新生成 |

```csharp
// 按 PeerId 查找本 Scene 里的实体
var entity = scene.GetEntity(peerId) as Player;                    // 不确定类型时用 as
if (scene.TryGetEntity<Player>(peerId, out var player)) { }        // 找到但类型不符时抛 InvalidCastException

// 拆出 Id 的各段（命名空间 Fantasy.IdFactory）；PeerIdStruct 用法相同，字段是 ProcessId、SceneId、Sequence
EntityIdStruct parsed = player.Id;   // 和 long 互相隐式转换
var createdAt = parsed.Time;         // 自起点（Fantasy.jsonc 的 entityIdEpoch，默认 2026-01-01 UTC）起的秒数，加上 EntityIdStruct.Epoch 就是 Unix 秒
var sceneId   = EntityIdStruct.GetSceneId(player.Id); // 是生成这个 Id 的 Scene，实体传送到别的 Scene 后也不变
```

SceneId 编进了实体 Id，所以 `Fantasy.jsonc` 里 Scene 的 `id` 上线后不要改。

实体和 Scene 上还有一个 `RuntimeId`，它和 `PeerId` 是同一个值，只是换了个名字：[Unity 客户端的实体系统](08-UnityEntity.md) 里运行时 Id 叫 `RuntimeId`，想让一段实体代码在服务器和 Unity 两边都能编译时，用 `RuntimeId` 和 `scene.GetEntity(entity.RuntimeId)`。两边的类型不同（服务器是 `UInt128`，Unity 是 `long`），共用的代码里用 `var` 接，不要写死类型。

## 5. EntityReference：安全引用

实体销毁后会回到对象池，被复用成另一个实体。字段里直接存实体，之后可能读到别人的数据。跨调用保存引用时用 `EntityReference<T>`：

```csharp
public sealed class Monster : Entity
{
    public EntityReference<Player> Target; // 不要写成 public Player Target;
}

monster.Target = player;          // 隐式转换，记下当时的 PeerId
Player target = monster.Target;   // 每次取值都核对 PeerId，实体已销毁或已被复用时得到 null
bool valid = monster.Target.IsValid;
monster.Target.Clear();

// T 只要求实现 IEntity，所以 EntityReference<Session> 也行，连接断开后自动失效。
// 它是 struct：赋给局部变量是复制，对副本调用 Clear() 不影响原字段。
```

## 6. 生命周期系统

实体的逻辑写在系统类里，**系统类必须标 `[Entity]`** 才会被注册。没标的不报错，只是永远不执行。`[Entity]` 是标在系统上的，名字容易误解，实体类本身不用标。

```csharp
using Fantasy.Entitas;

namespace MyGame.Systems;

// [Entity]             所有 Scene 生效
// [Entity("Map")]      只在 type 为 Map 的 Scene 生效
// [Entity("Gate,Map")] 多种 Scene，逗号分隔
[Entity]
public sealed class PlayerAwakeSystem : AwakeSystem<Player>
{
    // 系统只对类型完全等于 Player 的实体生效，不会作用到它的子类。
    protected override void Awake(Player self)
    {
        self.Level = 1;
        self.AddComponent<BagComponent>().Capacity = 40; // 作为组件时，Awake 执行时已经挂到父实体上，Parent 可用
    }
}

[Entity("Map")] // Gate 上创建的 Player 不会执行这个 Update
public sealed class PlayerUpdateSystem : UpdateSystem<Player>
{
    // Scene 主循环每一轮都执行，保持轻量。固定间隔的逻辑用定时器。
    protected override void Update(Player self) { }
}

[Entity]
public sealed class PlayerDestroySystem : DestroySystem<Player>
{
    // 子组件已经销毁，Scene、Id、Parent 还能读。对象池会复用实例，在这里清字段。
    protected override void Destroy(Player self)
    {
        self.Name = null;
        self.Level = 0;
    }
}
```

| 基类 | 执行时机 |
|------|----------|
| `AwakeSystem<T>` | 创建完成后执行一次。`AddComponent` 因同类型已存在而失败、用 `AddComponent(Entity)` 移动已有实体时不执行 |
| `UpdateSystem<T>` | Scene 主循环每轮一次。只有**创建时**这个类型有 Update 系统的实体才会登记；Update 过程中新建的实体从下一轮开始 |
| `DestroySystem<T>` | 销毁时一次，子组件先于父实体。`RemoveComponent(..., isDispose: false)` 不执行 |
| `DeserializeSystem<T>` | 反序列化出来的实体接入 Scene 时执行，**代替 Awake**，子组件先于父实体 |
| `TransferOutSystem<T>` / `TransferInSystem<T>` | Terminus 传送前 / 后执行，返回 `FTask`，框架会等它完成。只对被传送的实体本身执行，不递归到组件 |

各系统抛异常都只记日志，不影响实体本身和其他实体。传送到新 Scene 的实体走的是 `DeserializeSystem` 再 `TransferInSystem`，不执行 Awake，所以它的初始化逻辑要写在 `DeserializeSystem` 里。

热重载后，已登记 Update 的实体会换成新程序集里的系统；重载前创建、当时没有 Update 系统的实体不会补登记。见 [热重载](../05-Advanced/04-HotReload.md)。

## 7. 序列化：`[EntitySerialize]`

实体默认只存在于运行时。要让它能被序列化、传送或者保存到数据库，在**具体的实体类**上标 `[EntitySerialize]`。这个特性不会被子类继承，每个类要自己标。

三个开关**互相独立**，各管一条路径，打开一个不会顺带打开另一个：

| 开关 | 管的是 | 底层格式 | 要求 |
|------|--------|----------|------|
| `MemoryPack` | 你自己调用 `MemoryPackSerializer.Serialize<Entity>`；漫游 `OpenRoute(..., Entity args)` 带实体参数也走这条 | MemoryPack | `[MemoryPackable]` + `partial` |
| `Transfer` | Terminus 传送时，框架自动打包绑定的实体带到新 Scene | MemoryPack（框架内部调用） | `[MemoryPackable]` + `partial` |
| `Database` | 保存到 MongoDB | Bson（生成器单独生成读写代码） | 无 |

`Transfer` 底层也用 MemoryPack 编码字段，所以同样要求 `[MemoryPackable]` 和 `partial`，但这**不代表**你能自己序列化它。缺了这两个，编译报 FANTASY001；三个开关都不打开，报 FANTASY002。

```csharp
using Fantasy.Entitas;
using MemoryPack;

// 只参与传送：Terminus 传送时会被带走，但自己调用 MemoryPackSerializer.Serialize 会抛异常
[MemoryPackable, EntitySerialize(Transfer = true)]
public sealed partial class Hero : Entity
{
    public string Name;
}

// 只存数据库：不需要 [MemoryPackable] 和 partial。成员限制（FANTASY003）和分表见数据库文档
[EntitySerialize(Database = true)]
public sealed class HeroStatistics : Entity
{
    public long TotalKills;
}

// 三种都要，就都打开
[MemoryPackable, EntitySerialize(MemoryPack = true, Transfer = true, Database = true)]
public sealed partial class Bag : Entity
{
    public int Capacity;
}
```

### 各种情况的结果

**根实体**（你直接序列化、传送、保存的那个实体）：

| 根实体的开关 | 自己调用 `MemoryPackSerializer.Serialize<Entity>` | Terminus 传送 | 保存到数据库 |
|------|------|------|------|
| 打开 | 正常序列化 | 框架打包带到新 Scene，在那边还原、重新绑定，原 Scene 上的这一份一定销毁 | 正常保存 |
| 没打开 | 抛 `MemoryPackSerializationException`："... cannot be serialized" | **不抛异常，传送照样成功，但实体不会被带走**（见下方说明） | 抛 `BsonSerializationException`："... cannot be saved to the database" |

**子组件**：每条路径只带走**同样打开了这个开关**的子组件，没打开的直接跳过，不报错。被跳过的组件，它下面的子组件也一起跳过，即使它们打开了开关。例如：

```text
Player      [MemoryPack, Transfer, Database]
├─ Bag      [MemoryPack, Database]          自己序列化 ✓   传送 ✗（被跳过）   数据库 ✓
│  └─ Item  [MemoryPack, Transfer, Database] 自己序列化 ✓   传送 ✗（父组件 Bag 被跳过）  数据库 ✓
└─ Buff     [Transfer]                       自己序列化 ✗   传送 ✓            数据库 ✗
```

数据库路径还有一点不同：标了 `[SeparateTable]` 的组件不嵌在父实体的文档里，而是单独存一条记录，见 [数据库（MongoDB）](../02-Server/05-Database.md)。

**传送时实体没被带走会怎样**：Terminus 本身照常传送到新 Scene，源端的 `TransferOutSystem` 照常执行，但新 Scene 上的 Terminus 没有绑定实体。需要带过去的数据，要自己在 `OnTransferOut` 里写进 `TransferPayload`，在新 Scene 的 `OnTransferIn` 里重建实体并调用 `BindEntity`，这时才会执行 `TransferInSystem`。原 Scene 上的实体按绑定时的 `autoDispose` 决定是否销毁。详见 [漫游与传送](../03-Networking/06-Roaming.md)。

### 自己序列化和还原

```csharp
// 写入类型标识、Id、字段和打开了 MemoryPack 的子组件（递归）。Scene、PeerId、Parent 不写入
byte[] data = MemoryPackSerializer.Serialize<Entity>(bag);

// 还原并接入 Scene：分配新的 PeerId、执行 DeserializeSystem（不执行 Awake）、登记 Update。
// 数据里不是 Bag 时抛 InvalidCastException；返回的实体不进对象池，不用时自己 Dispose
var copy = Entity.Deserialize<Bag>(scene, data);

// 自己用 MemoryPackSerializer.Deserialize 还原的话，实体还没接入 Scene（IsDisposed 为 true），
// 必须再调用一次 Deserialize(scene) 才能用，而且只能调一次
var entity = (Bag)MemoryPackSerializer.Deserialize<Entity>(data);
entity.Deserialize(scene);

// 运行时查开关：IsSerializable 对应 MemoryPack，IsTransferable 对应 Transfer，IsPersistable 对应 Database
bool canTransfer = bag.IsTransferable;
```

> **注意**：类型标识是类型完整名的哈希，**改了实体的类名或命名空间后，旧数据就还原不了**。

## 相关文档

- [数据库（MongoDB）](../02-Server/05-Database.md)：保存、查询实体，分表
- [漫游与传送](../03-Networking/06-Roaming.md)：`Transfer`、传送系统
- [Scene 与生命周期](../02-Server/03-SceneAndLifecycle.md)：Scene 组件、实体表
- [定时器](04-Timer.md)
- [对象池与内存](07-ObjectPool.md)
