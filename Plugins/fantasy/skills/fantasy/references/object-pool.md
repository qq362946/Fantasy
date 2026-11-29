<!-- 由 Docs/04-CoreSystems/07-ObjectPool.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 对象池与内存

游戏服务器每秒要创建、丢弃大量短命对象：消息、实体、`FTask`、临时列表。频繁 `new` 会推高 GC 压力，高负载时表现为卡顿。框架提供了几层复用机制：

| 机制 | 复用的是什么 | 典型用途 |
|------|-------------|---------|
| `ObjectPool<T>` | 整个对象 | 实体、消息、自定义的临时对象 |
| `ObjectRuntimeTypePool` | 整个对象，按**实际类型**归还 | 只拿到基类或接口引用时，仍要还到正确的池 |
| `PooledList<T>` 等池化集合 | 内部数组（来自 `ArrayPool<T>`） | 方法内的临时集合 |
| `ListPool<T>` 等集合池 | 集合对象和它的内部数组 | 同上，连集合对象也不 `new` |

共同点：

- **线程本地**：每个线程、每种类型各有一份缓存，`Rent` / `Return` 不加锁。
- **后进先出**：优先复用最近归还的实例。
- **有上限**：空闲实例超过上限后不再保留，交给 GC。上限只限制池里留多少个，不限制能租出多少个。
- **只管缓存，不管内容**：池只维护 `IsRented` 标记，**不会重置你的字段**，也不会调用 `Dispose`。

框架内部已经在用池的对象（实体、协议消息、`FTask`）都是自动的，业务代码一般只在自己的高频临时对象上用到本文的 API。只有短生命周期、高频率的对象才值得池化，一次性或常驻的对象直接 `new` 更简单。

## 1. ObjectPool&lt;T&gt;

```csharp
using Fantasy;

// 能放进池的类型要实现 IObjectPool，只需要一个自动属性。
public sealed class DamageContext : IObjectPool
{
    // 租出时为 true、归还后为 false，由池维护，不要自己改。它是运行时状态，不要序列化。
    // 它能挡住“重复归还”和“归还没租过的对象”：new 出来的对象 IsRented 为 false，Return 会忽略它。
    // 但它识别不了“旧租约”：归还后对象又被别人租走，你再还一次，就把别人正在用的对象还了回去。
    // 所以归还后立刻丢掉引用，不要存进字段、闭包或异步回调里。
    public bool IsRented { get; set; }

    public long TargetId;
    public int Damage;

    public static DamageContext Create(long targetId, int damage)
    {
        var context = ObjectPool<DamageContext>.Rent(); // 缓存为空时 new T()
        context.TargetId = targetId;                   // 租到的可能是旧实例，所有字段都要重新赋值
        context.Damage = damage;
        return context;
    }

    public void Release()
    {
        TargetId = 0;                           // 归还前清理，池不会帮你做
        Damage = 0;
        ObjectPool<DamageContext>.Return(this); // null 或 IsRented 为 false 时直接忽略
    }
}

// 作用域内的临时对象用 Rent(out ...) + using，离开作用域自动归还，异常路径也不会漏。
// 注意它只归还、不重置字段，下一个租借者拿到的还是你留下的数据。
using (ObjectPool<DamageContext>.Rent(out var scratch))
{
    scratch.Damage = 10;
}

// 缓存为空时才调用生成器创建（比如要用带参数的构造函数）。生成器为 null 时抛 ArgumentNullException。
// 它和 Rent() 共享同一个缓存，所以池里可能混着两种方式创建的实例；在意这种差异就只用一个重载。
var buffer = ObjectPool<PathBuffer>.Rent(static () => new PathBuffer(1024));

// 每个线程、每个 T 最多保留 8192 个空闲实例，超出部分 Return 时只清掉 IsRented，不进池。
// Clear() 清空当前线程、当前 T 的空闲对象，不调用 Dispose，不影响其他线程和还没归还的对象。
```

## 2. ObjectRuntimeTypePool：按实际类型归还

`ObjectPool<T>` 按泛型参数分池：`ObjectPool<Base>.Return(derived)` 会把派生对象放进 `Base` 的池，下次 `ObjectPool<Base>.Rent()` 就可能拿到一个 `Derived`。只持有基类或接口引用、又要还到正确的池时，用 `ObjectRuntimeTypePool`：

```csharp
public abstract class BuffEffect : IObjectRuntimeTypePool // 继承自 IObjectPool
{
    public bool IsRented { get; set; }
}
public sealed class PoisonEffect : BuffEffect { public int DamagePerTick; }

var poison = ObjectRuntimeTypePool.Rent<PoisonEffect>();
BuffEffect effect = poison;             // 之后只持有基类引用
ObjectRuntimeTypePool.Return(effect);   // 按 GetType() 还到 PoisonEffect 的池，Rent<SlowEffect>() 永远拿不到它

// 和 ObjectPool<T> 的区别：每次多一次字典查找；没有 Rent(out ...)；Clear() 清空当前线程的所有类型。
// 两个池是独立的，从哪个池租就还到哪个池。
```

## 3. 线程模型

两种对象池的缓存都是每个线程一份。同一线程上的不同 Scene、不同组件共享同一个 `ObjectPool<T>`。

对象会**还到执行 `Return` 的那个线程**，不要求和租借的线程相同：在线程 A 上租、线程 B 上还，它就进入 B 的缓存。所以跨 `await` 持有池化对象是安全的，续体换了线程，归还就进新线程的池。

线程隔离只针对池本身：同一个对象不能被两个线程同时使用或同时归还，这要调用方保证。

## 4. 池化集合

### PooledList 等集合

`Fantasy.Collections.Pooled` 下的集合移植自开源库 Collections.Pooled，内部数组从 `ArrayPool<T>` 租借，用法和标准集合一样：

| 类型 | 对应的标准集合 | 额外的东西 |
|------|---------------|-----------|
| `PooledList<T>` | `List<T>` | `Span` 属性、`AddSpan`、`TryFind` / `TryFindLast`（代替 `Find`）、`GetRange` 返回 `Span<T>` |
| `PooledDictionary<TKey, TValue>` | `Dictionary<TKey, TValue>` | `AddRange`、`GetOrAdd`、`AddOrUpdate` |
| `PooledSet<T>` | `HashSet<T>` | 集合运算有 `ReadOnlySpan<T>` 重载 |
| `PooledStack<T>` / `PooledQueue<T>` | `Stack<T>` / `Queue<T>` | `RemoveWhere` |
| `PooledMemory<T>` | `IMemoryOwner<T>` | 长度在构造时固定，暴露 `Memory` / `Span` |

```csharp
using Fantasy.Collections.Pooled;

// Dispose 把内部数组还给 ArrayPool、元素数清零。之后集合对象还能继续用，再添加时重新租数组。
// 忘了 Dispose 不会出错，只是失去数组复用的好处。
using var list = scores.ToPooledList(); // 还有 ToPooledDictionary / ToPooledSet / ToPooledStack / ToPooledQueue
list.Sort();
foreach (var score in list.Span[..Math.Min(10, list.Count)]) { }
// 通过 Span、AddSpan 修改元素时集合不会更新版本号，“枚举期间集合被修改”的检查会被绕过。

using var counts = new PooledDictionary<string, int>();
counts.AddOrUpdate(word, 1, (_, old) => old + 1); // 不存在时写入 1，存在时用 updater 计算新值
var n = counts.GetOrAdd(target, 0);                // 存在则返回现有值，不存在则写入并返回
// 也有工厂重载 GetOrAdd(key, factory)、AddOrUpdate(key, addFactory, updater)，只在键不存在时调用工厂。

// 构造时可以传 ClearMode，控制数组还给 ArrayPool 前是否清零：
//   Auto（默认）T 是引用类型或包含引用时清零，避免数组持有对象无法回收；Always 总是清零；Never 从不清零。

// PooledMemory 是一次性的缓冲区：Dispose 归还数组，但长度不清零，之后再访问 Span / Memory 会抛异常。
using var bytes = new PooledMemory<byte>(count);
```

### 集合池：ListPool / DictionaryPool …

`Fantasy.Collections` 下的集合池把集合对象本身也放进 `ObjectPool<T>`，一次租借既不 `new` 集合对象，也不 `new` 内部数组：`ListPool<T>`、`HashSetPool<T>`、`StackPool<T>`、`QueuePool<T>`、`DictionaryPool<TKey, TValue>`、`OneToManyListPool<TKey, TValue>`、`SortedOneToManyListPool<TKey, TValue>`、`MemoryPool<T>`。

```csharp
using Fantasy.Collections;

// 推荐 using + Rent(out ...)：作用域结束时先 Dispose 集合（清空内容、归还内部数组），再把集合对象还给池。
using var listScope = ListPool<long>.Rent(out var nearby);
using var setScope = HashSetPool<long>.Rent(out var seen);
foreach (var id in candidates)
{
    if (seen.Add(id)) nearby.Add(id);
}

// 不用 using、手动 Rent / Return 时，Return 不会清空集合，必须自己先 Dispose 再 Return，否则下一个租借者会拿到你留下的元素。
var list = ListPool<int>.Rent();
try { list.Add(1); }
finally
{
    list.Dispose();
    ListPool<int>.Return(list);
}

// 方法内的临时集合用集合池，返回给调用方的集合不要用池，因为调用方不知道要归还。
// MemoryPool<T> 租到的是长度为 0 的 PooledMemory，需要固定长度的缓冲区就直接 new PooledMemory<T>(count)。
```

### OneToManyList：一对多映射

`OneToManyList<TKey, TValue>` 把一个键映射到一个 `PooledList<TValue>`，内部的列表自动从池里租借和归还。`SortedOneToManyList` 写法一样，只是键有序。

```csharp
using var scope = OneToManyListPool<int, long>.Rent(out var byTeam);

byTeam.Add(teamId, playerId);        // 追加到 teamId 的列表，没有就租一个新列表
byTeam.RemoveValue(teamId, playerId); // 移除一个值，列表空了会连同键一起移除并回收列表
byTeam.RemoveKey(teamId);            // 移除键并回收它的列表；Clear() 回收全部
// 还有 ContainsKey、Contains(key, value)、First(key)（没有返回 default），以及只读的 TryGetValue、索引器、Keys、Values、Count。
// foreach 直接遍历 KeyValuePair<TKey, PooledList<TValue>>，用的是结构体枚举器，不装箱。

if (byTeam.TryGetValue(teamId, out var members))
{
    // members 由 OneToManyList 管理，不要自己 Dispose 或归还；RemoveKey、Clear 之后也不要再引用它。
}
```

## 5. 框架中的池化对象

- **实体**：`Entity.Create`、`AddComponent`、`GetOrAddComponent` 都有 `isPool` 参数，默认 `true`，从池里租、销毁时自动归还。池化实体会被复用，要在销毁时清理自己的字段，见 [Entity 实体与组件](entity.md)。
- **协议消息**：生成的消息类用 `Xxx.Create()` 从池里租，发消息时不要 `new`。和“池不重置字段”的通则不同，**生成消息的 `Dispose()` 会在归还前重置所有字段**：标量置默认值，集合清空，嵌套消息递归 `Dispose()`。所以不要把同一个嵌套消息实例同时挂在两个消息上，外层消息归还后也不要继续持有它的嵌套消息。`AutoReturn` 的时机见 [协议导出工具](protocol-export.md#4-使用生成的代码)。
- **FTask**：任务、异步状态机、`WaitAll` 的内部对象都走池，对业务代码透明。池化的 `FTask` 只能 `await` 一次，见 [FTask 异步](ftask.md)。
- **网络内存流**：`NetworkBufferPool`（命名空间 `Fantasy.Stream`）缓存框架收发消息用的内存流，由打包器、解包器在内部使用，业务代码一般不用直接接触。新的流初始 512 字节，按需扩容，归还时清空数据但保留已扩容的缓冲区。每线程最多缓存 1024 个，超出时直接释放。

## 6. 客户端的差异

.NET 和 Unity 客户端的 `ObjectPool<T>`、`ObjectRuntimeTypePool` 和服务器一样，容量也是 8192。集合池有一处不同：客户端 `ListPool<T>.Rent(out var list)` 返回的作用域**只归还、不清空**，租到的集合可能还留着上一次的元素，**使用前先 `list.Clear()`**。

## 相关文档

- [Entity 实体与组件](entity.md)：实体的 `isPool` 与销毁
- [FTask 异步](ftask.md)
- [协议导出工具](protocol-export.md)：生成的消息类与 `Create()`
