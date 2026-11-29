using Fantasy.Entitas;
using Fantasy.Tasks;

namespace Fantasy.Database;

/// <summary>
/// 一个数据库。从 <see cref="World.Database"/> 取得，只能在所属 Scene 的线程上使用。
/// 只有标了 [EntitySerialize(Database = true)] 的实体才能保存；保存一个实体时，它下面同样标了的组件一起保存在同一条记录里。
/// collection 参数是集合（表）名，不传时用实体类型的名字。
/// </summary>
public interface IDatabase : IDisposable
{
    /// <summary>
    /// 数据库名。
    /// </summary>
    string Name { get; }

    /// <summary>
    /// 保存一个实体：已经存在（Id 相同）就整条替换，否则新增。调用时立刻取实体当前的数据，之后再改实体不影响这次保存。
    /// </summary>
    FTask Save(Entity entity, string collection = null);

    /// <summary>
    /// 新增一个实体。Id 已经存在时抛出异常。
    /// </summary>
    FTask Insert(Entity entity, string collection = null);

    /// <summary>
    /// 按 Id 查询一个实体，不存在时返回 null。
    /// isDeserialize 为 true 时把查到的实体（连同组件）接入当前 Scene；为 false 时调用方要自己调用 Entity.Deserialize(scene) 后才能使用。
    /// </summary>
    FTask<T> Query<T>(UInt128 id, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 指定 Id 的实体是否存在。
    /// </summary>
    FTask<bool> Exist<T>(UInt128 id, string collection = null) where T : Entity;

    /// <summary>
    /// 集合里的记录数。
    /// </summary>
    FTask<long> Count<T>(string collection = null) where T : Entity;

    /// <summary>
    /// 按 Id 删除一个实体，返回是否真的删掉了一条。
    /// </summary>
    FTask<bool> Remove<T>(UInt128 id, string collection = null) where T : Entity;
}
