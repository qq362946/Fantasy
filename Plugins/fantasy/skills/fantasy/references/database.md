<!-- 由 Docs/02-Server/05-Database.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 数据库（MongoDB）

框架内置 MongoDB 支持，用来把实体连同它的组件存进数据库，再按 Id 或条件查回来。存取的对象都是 [Entity](entity.md)，没用过实体的先看那篇的前几节。

- Bson 读写代码由源码生成器为每个实体生成，运行时不走驱动的反射映射，Native AOT 下可用。
- 目前只支持 MongoDB。

## 1. 配置

数据库写在 `Fantasy.jsonc` 的 `worlds[].databases` 里，Scene 用 `world` 字段指定自己属于哪个 World。字段说明见 [配置详解](configuration.md)。

```jsonc
"worlds": [
  {
    "id": 1,
    "name": "WorldA",
    "databases": [
      // 默认库，scene.World.Database 取到的就是它。没有标 default 时第一个是默认库，最多只能标一个。
      { "name": "fantasy_next", "type": "MongoDB", "connection": "mongodb://127.0.0.1:27017", "default": true },
      // 其他库用 scene.World.TryGetDatabase("fantasy_log", out var db) 取。
      // 带密码的连接串写成 ${环境变量名}，环境变量不存在时加载配置直接失败。
      { "name": "fantasy_log", "type": "MongoDB", "connection": "${FANTASY_LOG_MONGO}" }
    ]
  }
]
// 没写 connection 的库不连接。默认生成的配置就没写，所以开箱运行时 scene.World.Database 是 null，要用就加上。
```

Scene 创建时，框架为每个写了 `connection` 的库建立连接，并在后台 ping 一次，结果写进日志（只有主机和端口，不打印用户名密码）：

```text
Database connected: 'fantasy_next' at 127.0.0.1:27017, scene Gate (id 1), world WorldA (id 1), 3 ms.
Database unreachable: 'fantasy_next' at 127.0.0.1:27017, ... gave up after 30012 ms. Check the connection string and the network.
```

**连不上不会阻止服务器启动**，之后每次数据库操作在驱动超时后抛 `TimeoutException`，超时可以用连接串的 `serverSelectionTimeoutMS` 调。连接串格式错误、`type` 不是 MongoDB 时，只记一条 `Log.Error`、跳过这个库，不影响其他库和 Scene 启动，所以启动后要留意日志。

## 2. 拿到数据库

```csharp
using Fantasy.Database;

// scene 来自消息处理器的 session.Scene、PeerRPC 的 scene 参数、SceneLifecycle 的参数，或 entity.Scene。
// 每个 Scene 有自己的 World 实例和一组连接，随 Scene 创建和销毁。
IDatabase database = scene.World?.Database; // World 没配置任何库时 scene.World 是 null；默认库没连接或创建失败时 Database 是 null

scene.World.TryGetDatabase("fantasy_log", out var logDatabase); // 按名字取，只能取到成功创建的库

var mongo = (MongoDatabase)scene.World.Database; // 驱动的 FilterDefinition 条件、批量新增、建索引要转成 MongoDatabase

// 数据库只能在所属 Scene 的线程上用，不要交给别的 Scene 或线程；要操作别的 Scene 的数据，给它发消息。
// SceneLifecycle.OnCreate 时数据库已经可用，适合加载数据、建索引；OnDestroy 最先执行，这时数据库还能用，适合最后一次保存。
```

## 3. 让实体可以保存

```csharp
using Fantasy.Entitas;
using MongoDB.Bson.Serialization.Attributes;

// 标 [EntitySerialize(Database = true)] 就能保存，不需要 [MemoryPackable] 和 partial。
// 这个特性不会被子类继承，子类也要保存就自己再标一次。
[EntitySerialize(Database = true)]
public sealed class Player : Entity
{
    // 保存：公共的、可读可写的实例字段和属性，包括基类里的。
    // 不保存：private / protected、只读字段、只有 getter 的属性、static，以及 Scene、PeerId 等运行时状态。
    public string Account;
    public int Level;
    public bool Online;
    public DateTime Created;               // 按 UTC 毫秒精度保存
    public List<int> Titles;
    public Dictionary<int, long> Currencies;

    [BsonElement("lv")] public int VipLevel;     // 在库里叫 lv
    [BsonIgnore]        public long LastHeartbeat; // 不保存
}

// 也标了 Database 的组件，和父实体存在同一条记录里，加载时整棵树一起还原。没标的组件不保存。
[EntitySerialize(Database = true)]
public sealed class PlayerSettings : Entity
{
    public bool Music;
}
```

支持的成员类型：

| 类别 | 类型 |
|------|------|
| 基础类型 | `bool`、`char`、`byte`/`sbyte`、`short`/`ushort`、`int`/`uint`、`long`/`ulong`、`float`、`double`、`decimal`、`string` |
| 其他值 | `DateTime`、`UInt128`、`Int128`、枚举、`byte[]`、可空值类型 `T?` |
| 集合 | `T[]`、`List<T>`、`HashSet<T>`、`Dictionary<K, V>`（`K` 是 `string`、整数或枚举） |
| 自定义类型 | 由以上类型组成的 `class` / `struct`，可以嵌套。`class` 要非抽象、有 public 无参构造；类型要是 public 或本程序集的 internal；至少有一个可保存的公共成员，所以 `Guid`、`TimeSpan` 不支持。其中的属性只保存自动属性（`{ get; set; }`），手写 `get` / `set` 的不保存，所以 `Unity.Mathematics.float3` 只存 `x`、`y`、`z` |

其他类型编译时报 **FANTASY003**，换成支持的类型或加 `[BsonIgnore]`。实体不能当字段保存，要作为组件挂上去。

一个实体在库里是一个文档：

```text
{
  _id: <Int64，实体 Id>,
  _t:  "MyGame.Model.Player",                       // 类型完整名
  Account: "...", Level: 10, lv: 3, ...,
  _c: [ { _id: ..., _t: "MyGame.Model.PlayerSettings", Music: true } ]   // 组件，同样的格式递归；没有组件时没有 _c
}
```

- **加字段、删字段都安全**：旧记录里没有的字段读出来是默认值，库里有、类型上删掉的字段读取时跳过。
- **改类名或命名空间会读不出旧数据**：`_t` 是完整类型名，读取时抛 `BsonSerializationException`，改名前先迁移数据。
- **集合名默认是类型短名**（`Player`）。两个命名空间下的同名实体会落进同一个集合，查询读到另一种类型的记录时抛 `InvalidCastException("The record holds X, not Y")`。

## 4. 按 Id 增删改查

`IDatabase` 上按 Id 的操作（按 Lambda 条件的见第 5 节）：

```csharp
public static async FTask<Player> LoadOrCreate(Scene scene, long playerId, string account)
{
    var database = scene.World.Database;

    // 查出来的实体默认还没接入 Scene（IsDisposed 为 true），不能直接用。
    // isDeserialize: true 让框架立即接入 Scene，并执行整棵树的 DeserializeSystem（代替 Awake）。要用的数据都传 true；
    // 只读一眼就丢的可以不传，之后要用再自己调用一次 player.Deserialize(scene)。不存在返回 null。
    var player = await database.Query<Player>(playerId, isDeserialize: true);
    if (player != null) return player;

    player = Entity.Create<Player>(scene, playerId); // 按业务 Id 查找的数据，创建时指定 Id
    player.Account = account;
    player.AddComponent<PlayerSettings>();

    // Insert 只新增，Id 已存在时抛 MongoWriteException，不会悄悄覆盖。新建用 Insert，更新用 Save。
    await database.Insert(player);
    return player;
}

public static async FTask LevelUp(Player player)
{
    player.Level++;
    // Save：Id 存在就整条替换，否则新增。调用的那一刻就取走数据，之后再改实体不影响这次保存。
    await player.Scene.World.Database.Save(player);
}

// 其他：Exist<Player>(id)、Count<Player>()、Remove<Player>(id)（返回是否真的删掉了一条）。
//
// 同一个 Id 的 Save / Insert / Query / Remove 自动排队，先发起的保存一定先落库（Exist、Count 不排队）。
//
// 每个方法都有可选的 collection 参数，不传时：
//   Save / Insert 用实体的实际类型名；Query<T> / Exist<T> / Count<T> / Remove<T> 用 T 的类型名。
//   所以 Save(hero) 之后用基类 Query<Unit>(id) 查不到，用实际类型查，或两边都传 collection。
```

## 5. 按条件查询

条件写成 Lambda 的查询、排序、分页、统计、删除在 `IDatabase` 上，不用转换。驱动的 `FilterDefinition<RawBsonDocument>` 条件（同名重载）、批量写、建索引是 `MongoDatabase` 的方法：

```csharp
var database = scene.World.Database;
var mongo = (MongoDatabase)database;
var level = MongoFilter.Field<Player>(d => d.Level); // 成员在库里的字段名，[BsonElement] 改过名也不会写错

await database.Query<Player>(d => d.Level > 10 && d.Online);                         // 全部满足条件的
await database.QueryOrderBy<Player>(d => d.Online, level, isAscending: false);       // 排序，orderBy 也可以直接写 d => d.Level
await database.QueryByPageOrderBy<Player>(d => d.Online, pageIndex: 1, pageSize: 20, level); // 排序后分页，pageIndex 从 1 开始
var (count, page) = await database.QueryCountAndByPage<Player>(d => d.Level >= 10, 1, 20, level, isAscending: false); // 分页并返回总数
await database.First<Player>(d => d.Account == account);                             // 第一个，没有返回 null
await database.Count<Player>(d => d.Online);
await database.Exist<Player>(d => d.Account == account);
await database.Sum<Player>(d => d.Level >= 10, d => d.Level);                         // 求和，小数取整，没有记录时为 0
await database.Remove<Player>(d => d.Level <= 1 && d.Created < before);              // 返回删除条数；FilterDefinition 版本不能传 null

// 只取部分字段：查出来的实体缺字段，不要再 Save 回去，否则没取的字段会被默认值覆盖。要带组件就把 "_c" 也列上。
await database.QueryFields<Player>(d => d.Online, new[] { MongoFilter.Field<Player>(d => d.Account) });

// 批量新增，不传 collection 时用 T 的集合名。不是事务：遇到已存在的 Id 抛异常，前面的已经写入。
await mongo.InsertBatch(players);

// 建索引，已存在时什么都不做，适合在 OnCreate 里调用
await mongo.CreateIndex<Player>(level);
await mongo.CreateIndex<Player>(
    Builders<RawBsonDocument>.IndexKeys.Ascending(MongoFilter.Field<Player>(d => d.Account)),
    new CreateIndexOptions { Unique = true });

// QueryByPage（不排序）各页之间的顺序没有保证，翻页一定要排序。
// pageIndex < 1、pageSize <= 0 抛 ArgumentOutOfRangeException。
// 按条件的操作不参与按 Id 的排队。
```

### Lambda 条件的写法

Lambda 由 `MongoFilter` 自己翻译成 Mongo 条件，不经过驱动的 LINQ，AOT 下可用。右边的值在构建条件时求值，可以是常量、变量、成员或方法调用的结果。

```csharp
d => d.Level > 10                // 比较，字段写在哪一边都行
d => d.Name == name              // 等于 / 不等于，也可以和 null 比
d => d.Level > 1 && !d.Online    // && || !
d => d.Position.X > 1            // 嵌套成员
d => d.Id == id                  // 实体 Id（Entity 的运行时成员里只有 Id 能用）
d => ids.Contains(d.Level)       // 字段值在集合里（$in）
d => d.Titles.Contains(3)        // 数组字段包含某个值
d => d.Name.StartsWith("a")      // StartsWith / EndsWith / Contains，转成正则并转义特殊字符
d => true                        // 全部
// 枚举按底层整数比较：32 位以内存成 Int32，更宽的存成 Int64。

// 下面这些抛 NotSupportedException，并指出是哪一段：
d => d.Level + 1 > 5             // 对字段做运算，改成 d => d.Level > 4
d => d.Level > d.Exp             // 两个字段互相比较
d => d.Name.ToUpper() == "A"     // 对字段调用方法、取字段的成员（d.Name.Length）
d => d.LastHeartbeat > 0         // [BsonIgnore] 的成员不在库里
```

Lambda 只能用实体**自己的**成员。组件里的字段、或者 Lambda 表达不了的条件，用驱动的写法，字段名是库里的名字：

```csharp
await mongo.Query<Player>(Builders<RawBsonDocument>.Filter.Gt("Level", 10));
await mongo.Query<Player>("{ Account: 'hero' }");                                  // Json 字符串
await mongo.Count<Player>(Builders<RawBsonDocument>.Filter.Eq("_c.Music", true)); // 组件字段：_c 是组件数组

// 没有封装的操作（聚合、事务等）用 mongo.Database（驱动的 IMongoDatabase）或 mongo.GetCollection(name)。
// _id 是 Int64，按 Id 过滤用 MongoDatabase.IdFilter(id)。这部分自己定义的 POCO 不在框架的 AOT 保证之内。
```

### 不是 Entity 的普通对象

日志、排行榜快照这类不需要挂在 Scene 上的数据，可以直接存普通的类，用 `IDatabase` 上名字带 `Object` 的一组方法。对象由驱动用反射序列化，**不支持 Native AOT**；要支持 AOT 请用 Entity。

```csharp
public sealed class LoginLog
{
    public long Id;        // 主键：名字是 Id 的成员，或者标 [BsonId]。没有主键时抛 InvalidOperationException
    public string Account;
    public DateTime Time;
}

var database = scene.World.Database; // 集合名默认是类型名，每个方法都可以传 collection

await database.InsertObject(log);                    // Id 已存在时抛异常
await database.SaveObject(log);                      // 存在就整条替换，否则新增；调用时立刻取数据
await database.InsertObjects(list);
await database.QueryObject<LoginLog>(id);            // 按主键，没有返回 null
await database.QueryObjects<LoginLog>(d => d.Account == account);
await database.QueryObjects<LoginLog>(d => d.Time > since, orderBy: d => d.Time, isAscending: false, pageIndex: 1, pageSize: 20);
await database.FirstObject<LoginLog>(d => d.Account == account);
await database.CountObjects<LoginLog>();             // 不传条件是整个集合
await database.ExistObject<LoginLog>(d => d.Account == account);
await database.RemoveObject<LoginLog>(id);           // 返回是否删掉了一条
await database.RemoveObjects<LoginLog>(d => d.Time < before); // 返回删除条数

// Lambda 由驱动的 LINQ 翻译，能写的比 Entity 的多，字段名、[BsonElement] 等都按驱动的规则。
// 和 Entity 不同，同一个主键的操作不排队：同时发起的两次保存谁先落库没有保证。
// T 不能是 Entity。别的操作用 ((MongoDatabase)database).Database.GetCollection<T>(name)。
```

## 6. 分表：`[SeparateTable]`

标了 `Database` 的组件默认和父实体存在同一条记录里，`Save(player)` 每次整条重写。背包、任务这种又大又经常变的组件，可以单独存一个集合，只保存它自己：

```csharp
[EntitySerialize(Database = true)]
public sealed class Hero : Entity
{
    public string Name;
}

// 单独存进 HeroBag 集合，Id 和 Hero 相同。第一个参数是它属于哪种实体，声明在基类上对子类同样有效。
// 要求：标 Database = true、集合名不为空、不能是 IMultiComponent、rootType 本身不能是分表组件（不能嵌套），
// 否则编译报 FANTASY004。
[EntitySerialize(Database = true), SeparateTable(typeof(Hero), "HeroBag")]
public sealed class HeroBag : Entity
{
    public List<int> ItemIds = new();
}

var database = scene.World.Database;

// 普通的 Save / Query / Remove 只处理实体自己那条记录，不碰分表。整体操作要用这几个扩展方法：
await database.SaveWithSeparateTables(hero);                          // Hero 和 HeroBag 各写一条。同一刻取数据，但不是事务，某个失败时其余照写，最后抛第一个错误
var loaded = await database.QueryWithSeparateTables<Hero>(scene, id, isDeserialize: true); // 连分表组件一起加载
await database.LoadSeparateTables(hero);                              // 给已有的实体补加载分表组件，已挂着的不替换
await database.RemoveWithSeparateTables<Hero>(id);                    // 连分表记录一起删

// 只保存背包：普通 Save 会自动存进 HeroBag 集合，不重写 Hero。
await database.Save(hero.GetComponent<HeroBag>());
```

存进库里是两条记录：

```text
集合 Hero:     { _id: <heroId>, _t: "...Hero", Name: "..." }
集合 HeroBag:  { _id: <heroId>, _t: "...HeroBag", ItemIds: [1001] }   // HeroBag 自己的组件放在这条记录的 _c 里
```

## 7. 自定义 MongoClient

默认用 `new MongoClient(connectionString)`。要设置连接池、超时、TLS 等，继承 `MongoDatabaseLifecycle`：

```csharp
using Fantasy.Assembly;
using Fantasy.Database;
using MongoDB.Driver;

// [Collectible] 对所有 Scene 生效，[Collectible("Map")] 只对 Map。
// 每种 Scene 最多匹配一个，匹配到多个（比如同时有 [Collectible] 和 [Collectible("Map")]）时，
// 这个 Scene 的数据库创建失败并记 Log.Error，Scene 照常启动但数据库为 null，要看日志才能发现。
[Collectible]
public sealed class GameMongoLifecycle : MongoDatabaseLifecycle
{
    // Scene 创建数据库时调用，connectionString 已经替换过 ${...}。热重载不会重新调用。
    // 不能返回 null；每次都返回新的客户端，不要缓存共用，Scene 销毁时框架会 Dispose 它。
    protected override MongoClient OnCreateClient(Scene scene, string connectionString, string databaseName, World world)
    {
        var settings = MongoClientSettings.FromConnectionString(connectionString);
        settings.MaxConnectionPoolSize = 50;
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
        settings.ApplicationName = $"{world.Name}-{scene.SceneType}-{scene.SceneConfigId}";
        return new MongoClient(settings);
    }
}
```

## 相关文档

- [Entity 实体与组件](entity.md)：`[EntitySerialize]` 三个开关的区别
- [Fantasy.jsonc 配置详解](configuration.md)
- [Scene 与生命周期](scene-lifecycle.md)：`OnCreate`、`OnDestroy` 的时机
