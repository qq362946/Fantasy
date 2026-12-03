using System.Linq.Expressions;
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

    #region Entity对象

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
    FTask<T> Query<T>(long id, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 指定 Id 的实体是否存在。
    /// </summary>
    FTask<bool> Exist<T>(long id, string collection = null) where T : Entity;

    /// <summary>
    /// 集合里的记录数。
    /// </summary>
    FTask<long> Count<T>(string collection = null) where T : Entity;

    /// <summary>
    /// 按 Id 删除一个实体，返回是否真的删掉了一条。
    /// </summary>
    FTask<bool> Remove<T>(long id, string collection = null) where T : Entity;

    #endregion

    #region 按 Lambda 条件

    // 条件写成 Lambda：database.Query<Role>(d => d.Level > 10 && d.Name == name)。能写什么见 MongoFilter。
    // 这些操作不针对某一个 Id，所以不和按 Id 的操作排队。pageIndex 从 1 开始。
    // 字符串形式的 orderBy / fields 是保存时的字段名：成员名，或者 [BsonElement] 指定的名字。

    /// <summary>
    /// 查询满足条件的全部实体。
    /// </summary>
    FTask<List<T>> Query<T>(Expression<Func<T, bool>> filter, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 查询满足条件的全部实体，按 orderBy 字段排序。
    /// </summary>
    FTask<List<T>> QueryOrderBy<T>(Expression<Func<T, bool>> filter, string orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 排序字段也用 Lambda 指定：database.QueryOrderBy&lt;Role&gt;(d => d.Level > 10, d => d.Exp)。
    /// </summary>
    FTask<List<T>> QueryOrderBy<T>(Expression<Func<T, bool>> filter, Expression<Func<T, object>> orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 分页查询。不排序时各页之间的顺序没有保证，翻页请用 QueryByPageOrderBy。
    /// </summary>
    FTask<List<T>> QueryByPage<T>(Expression<Func<T, bool>> filter, int pageIndex, int pageSize, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 按 orderBy 字段排序后分页查询。
    /// </summary>
    FTask<List<T>> QueryByPageOrderBy<T>(Expression<Func<T, bool>> filter, int pageIndex, int pageSize, string orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 按 Lambda 指定的字段排序后分页查询。
    /// </summary>
    FTask<List<T>> QueryByPageOrderBy<T>(Expression<Func<T, bool>> filter, int pageIndex, int pageSize, Expression<Func<T, object>> orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 分页查询，同时返回满足条件的总数。orderBy 为 null 时不排序。
    /// </summary>
    FTask<(long Count, List<T> Entities)> QueryCountAndByPage<T>(Expression<Func<T, bool>> filter, int pageIndex, int pageSize, string orderBy = null, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 只取指定的字段，其余字段保持默认值，用来减少传输量。
    /// 注意：这样查出来的实体是不完整的，不要再 Save 回去，否则没取的字段会被默认值覆盖。
    /// </summary>
    FTask<List<T>> QueryFields<T>(Expression<Func<T, bool>> filter, string[] fields, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 满足条件的第一个实体，没有时返回 null。
    /// </summary>
    FTask<T> First<T>(Expression<Func<T, bool>> filter, bool isDeserialize = false, string collection = null) where T : Entity;

    /// <summary>
    /// 满足条件的记录里某个数值字段的总和。没有记录时是 0；字段是小数时结果取整。
    /// </summary>
    FTask<long> Sum<T>(Expression<Func<T, bool>> filter, Expression<Func<T, object>> field, string collection = null) where T : Entity;

    /// <summary>
    /// 满足条件的记录数。
    /// </summary>
    FTask<long> Count<T>(Expression<Func<T, bool>> filter, string collection = null) where T : Entity;

    /// <summary>
    /// 是否存在满足条件的记录。
    /// </summary>
    FTask<bool> Exist<T>(Expression<Func<T, bool>> filter, string collection = null) where T : Entity;

    /// <summary>
    /// 删除满足条件的全部记录，返回删掉的条数。
    /// </summary>
    FTask<long> Remove<T>(Expression<Func<T, bool>> filter, string collection = null) where T : Entity;

    #endregion

    #region 普通对象（不是 Entity）

    // 对象由数据库驱动用反射序列化，所以这一组方法不支持 Native AOT；要支持 AOT 请用 Entity。
    // 对象要有主键：名字是 Id 的成员，或者标了 [BsonId] 的成员。T 不能是 Entity。collection 不传时用 T 的类型名。
    // 和 Entity 不同，同一个主键的操作不排队：同时发起的两次保存谁先落库没有保证。

    /// <summary>
    /// 保存一个对象：主键已经存在就整条替换，否则新增。调用时立刻取对象当前的数据，之后再改对象不影响这次保存。
    /// </summary>
    FTask SaveObject<T>(T obj, string collection = null) where T : class;

    /// <summary>
    /// 新增一个对象。主键已经存在时抛出异常。
    /// </summary>
    FTask InsertObject<T>(T obj, string collection = null) where T : class;

    /// <summary>
    /// 一次新增多个对象。其中有主键已经存在的会抛出异常，排在它前面的已经写入。
    /// </summary>
    FTask InsertObjects<T>(IEnumerable<T> objects, string collection = null) where T : class;

    /// <summary>
    /// 按主键查询一个对象，不存在时返回 null。
    /// </summary>
    FTask<T> QueryObject<T>(object id, string collection = null) where T : class;

    /// <summary>
    /// 查询满足条件的对象。orderBy 为 null 时不排序；pageSize 为 0 时不分页，否则 pageIndex 从 1 开始。
    /// </summary>
    FTask<List<T>> QueryObjects<T>(Expression<Func<T, bool>> filter, Expression<Func<T, object>> orderBy = null, bool isAscending = true, int pageIndex = 0, int pageSize = 0, string collection = null) where T : class;

    /// <summary>
    /// 满足条件的第一个对象，没有时返回 null。
    /// </summary>
    FTask<T> FirstObject<T>(Expression<Func<T, bool>> filter, string collection = null) where T : class;

    /// <summary>
    /// 满足条件的记录数。filter 为 null 时是整个集合的记录数。
    /// </summary>
    FTask<long> CountObjects<T>(Expression<Func<T, bool>> filter = null, string collection = null) where T : class;

    /// <summary>
    /// 是否存在满足条件的记录。
    /// </summary>
    FTask<bool> ExistObject<T>(Expression<Func<T, bool>> filter, string collection = null) where T : class;

    /// <summary>
    /// 按主键删除一个对象，返回是否真的删掉了一条。
    /// </summary>
    FTask<bool> RemoveObject<T>(object id, string collection = null) where T : class;

    /// <summary>
    /// 删除满足条件的全部记录，返回删掉的条数。为了避免误删整个集合，filter 不能为 null。
    /// </summary>
    FTask<long> RemoveObjects<T>(Expression<Func<T, bool>> filter, string collection = null) where T : class;

    #endregion
}
