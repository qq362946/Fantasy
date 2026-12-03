using Fantasy.Entitas;
using Fantasy.Helper;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
// ReSharper disable IntroduceOptionalParameters.Global

namespace Fantasy.Database;

/// <summary>
/// MongoDB 数据库。
/// 和驱动之间只传原始的 Bson 字节（RawBsonDocument）：实体在 Scene 线程上用生成的代码序列化 / 反序列化，
/// 驱动不接触实体对象，所以不走驱动的反射映射，驱动在别的线程上工作时也不会读到改了一半的实体。
/// </summary>
public sealed class MongoDatabase : IDatabase
{
    private Scene _scene;
    private MongoClient _client;
    private IMongoDatabase _database;
    // 同一个 Id 的操作排队执行：先发起的保存一定先落库，查询不会读到写了一半的顺序。
    private CoroutineLock _lock;

    public string Name { get; private set; }

    /// <summary>
    /// 驱动的数据库对象：这里没有封装的操作（索引、聚合、事务等）可以直接用它做。
    /// </summary>
    public IMongoDatabase Database => _database;

    internal MongoDatabase(Scene scene, string connectionString, string name) : this(scene, connectionString, name, null)
    {
    }

    // world：这个数据库属于哪个 World，只用来写日志；不知道时传 null。
    internal MongoDatabase(Scene scene, string connectionString, string name, World world)
    {
        BsonRegistration.Ensure();
        _scene = scene;
        Name = name;
        // 创建客户端不会连接服务器，第一次操作时才连。怎么创建由业务层的 MongoDatabaseLifecycle 决定。
        _client = FindLifecycle(scene).OnCreateClient(scene, connectionString, name, world)
                  ?? throw new InvalidOperationException($"MongoDatabaseLifecycle.OnCreateClient returned null for database '{name}' on scene '{scene.SceneType}'.");
        _database = _client.GetDatabase(name);
        _lock = scene.CreateCoroutineLock(HashCodeHelper.ComputeHash64("Fantasy.Database." + name));

        // 日志里说清楚是哪个库、连的哪台服务器、给哪个 Scene 和 World 用的：Scene 一多，只有库名分不出来。
        // 服务器地址取自解析后的设置，只有主机和端口，不会把连接串里的用户名和密码打进日志。
        var description = $"'{name}' at {string.Join(",", _client.Settings.Servers.Select(static server => $"{server.Host}:{server.Port}"))}, scene {scene.SceneType} (id {scene.SceneConfigId})";

        if (world != null)
        {
            description += $", world {world.Name} (id {world.Id})";
        }

        _ = Ping(_database, description);
    }

    private sealed class DefaultLifecycle : MongoDatabaseLifecycle { }

    private static readonly MongoDatabaseLifecycle Default = new DefaultLifecycle();

    /// <summary>
    /// 从所有已注册的程序集里找这种 Scene 的 <see cref="MongoDatabaseLifecycle"/>；没有时用默认的，多于一个时抛异常（配置错误，启动时就暴露）。
    /// </summary>
    private static MongoDatabaseLifecycle FindLifecycle(Scene scene)
    {
        var lifecycles = AssemblyManifest.Manifests.Values
            .SelectMany(manifest => manifest.CreateCollected<MongoDatabaseLifecycle>(scene.SceneType))
            .ToList();

        return lifecycles.Count switch
        {
            0 => Default,
            1 => lifecycles[0],
            _ => throw new InvalidOperationException(
                $"Scene '{scene.SceneType}' has {lifecycles.Count} MongoDatabaseLifecycle classes, only one is allowed: {string.Join(", ", lifecycles.Select(static lifecycle => lifecycle.GetType().FullName))}")
        };
    }

    // 启动时探测一次，让连不上的问题在日志里立刻可见，而不是等到第一次存取。
    // 这个方法是在 Scene 初始化期间调用的，那时的同步上下文是临时的，初始化一结束就关闭、不再处理任何回调。
    // 所以这里不能回到调用时的上下文（ConfigureAwait(false)）：否则数据库应答回来时上下文已经关了，后面的代码永远不会执行。
    // 它只打日志，不碰 Scene 的任何状态，在线程池上继续执行是安全的。
    private static async Task Ping(IMongoDatabase database, string description)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            await database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1)).ConfigureAwait(false);
            Log.Info($"Database connected: {description}, {watch.ElapsedMilliseconds} ms.");
        }
        catch (Exception e)
        {
            Log.Error($"Database unreachable: {description}, gave up after {watch.ElapsedMilliseconds} ms. Check the connection string and the network.\n{e.Message}");
        }
    }

    /// <summary>
    /// 取一个集合，文档是原始的 Bson 字节。用 <see cref="ToDocument"/> 和 <see cref="ToEntity"/> 在实体和文档之间转换。
    /// </summary>
    public IMongoCollection<RawBsonDocument> GetCollection(string collection)
    {
        return _database.GetCollection<RawBsonDocument>(collection);
    }

    /// <summary>
    /// 把实体当前的数据序列化成文档。
    /// </summary>
    public static RawBsonDocument ToDocument(Entity entity)
    {
        using var stream = new MemoryStream();
        using var writer = new BsonBinaryWriter(stream);
        entity.WriteBson(writer);
        writer.Flush();
        return new RawBsonDocument(stream.ToArray());
    }

    /// <summary>
    /// 从文档还原实体。还原出来的实体还没有接入 Scene。
    /// </summary>
    public static Entity ToEntity(RawBsonDocument document)
    {
        using var stream = new ByteBufferStream(document.Slice, false);
        using var reader = new BsonBinaryReader(stream);
        return Entity.ReadBson(reader);
    }

    /// <summary>
    /// 按 Id 查找的过滤条件。
    /// </summary>
    public static BsonDocument IdFilter(long id) => new("_id", id);

    private static string CollectionName(Entity entity, string collection)
    {
        if (entity == null)
        {
            throw new ArgumentNullException(nameof(entity));
        }

        if (entity.Id == 0)
        {
            throw new InvalidOperationException($"{entity.GetType().Name} has been disposed and cannot be saved");
        }

        // 分表的组件存进它自己指定的集合。
        return collection ?? entity.Factory.SeparateTable ?? entity.Factory.Type.Name;
    }

    public async FTask Save(Entity entity, string collection = null)
    {
        collection = CollectionName(entity, collection);
        var id = entity.Id;
        // 等锁之前就取数据：这次保存存的是调用这一刻的实体。
        var document = ToDocument(entity);

        using (await _lock.Wait(id))
        {
            await GetCollection(collection).ReplaceOneAsync(IdFilter(id), document, new ReplaceOptions { IsUpsert = true });
        }
    }

    public async FTask Insert(Entity entity, string collection = null)
    {
        collection = CollectionName(entity, collection);
        var id = entity.Id;
        var document = ToDocument(entity);

        using (await _lock.Wait(id))
        {
            await GetCollection(collection).InsertOneAsync(document);
        }
    }

    public async FTask<T> Query<T>(long id, bool isDeserialize = false, string collection = null) where T : Entity
    {
        using (await _lock.Wait(id))
        {
            using var document = await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).Find(IdFilter(id)).FirstOrDefaultAsync();
            return document == null ? null : Bind<T>(document, isDeserialize);
        }
    }

    #region 按条件

    // 下面这些方法的过滤条件用驱动的 Builders<RawBsonDocument>.Filter 按字段名来写，比如 Filter.Gt("Level", 10)；
    // 也可以直接传 Json 字符串（"{ Level: { $gt: 10 } }"）或 BsonDocument，驱动会自动转换。
    // 字段名是保存时的名字：成员名，或者 [BsonElement] 指定的名字。组件里的字段用 "_c.字段名"。
    // 这些操作不针对某一个 Id，所以不排队。

    // 所有按条件的查询都从这里拼出来。orderBy 为 null 时不排序；pageSize 为 0 时不分页。页码从 1 开始。
    internal IFindFluent<RawBsonDocument, RawBsonDocument> Find<T>(FilterDefinition<RawBsonDocument> filter, string orderBy, bool isAscending, int pageIndex, int pageSize, string collection)
    {
        if (pageSize < 0 || pageSize > 0 && pageIndex < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"pageIndex starts at 1 and pageSize must be positive, got pageIndex {pageIndex}, pageSize {pageSize}");
        }

        var find = GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).Find(filter ?? FilterDefinition<RawBsonDocument>.Empty);

        if (orderBy != null)
        {
            find = find.Sort(isAscending ? Builders<RawBsonDocument>.Sort.Ascending(orderBy) : Builders<RawBsonDocument>.Sort.Descending(orderBy));
        }

        // 用 long 算再检查：页码很大时 int 乘法会溢出成负数。
        return pageSize == 0 ? find : find.Skip(checked((int)((long)(pageIndex - 1) * pageSize))).Limit(pageSize);
    }

    private async FTask<List<T>> ToList<T>(IFindFluent<RawBsonDocument, RawBsonDocument> find, bool isDeserialize) where T : Entity
    {
        var documents = await find.ToListAsync();
        var entities = new List<T>(documents.Count);

        foreach (var document in documents)
        {
            using (document)
            {
                entities.Add(Bind<T>(document, isDeserialize));
            }
        }

        return entities;
    }

    /// <summary>
    /// 查询满足条件的全部实体。filter 为 null 时查询整个集合。
    /// </summary>
    public FTask<List<T>> Query<T>(FilterDefinition<RawBsonDocument> filter, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return ToList<T>(Find<T>(filter, null, true, 0, 0, collection), isDeserialize);
    }

    /// <summary>
    /// 查询满足条件的全部实体，按 orderBy 字段排序。
    /// </summary>
    public FTask<List<T>> QueryOrderBy<T>(FilterDefinition<RawBsonDocument> filter, string orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return ToList<T>(Find<T>(filter, orderBy ?? throw new ArgumentNullException(nameof(orderBy)), isAscending, 0, 0, collection), isDeserialize);
    }

    /// <summary>
    /// 分页查询。pageIndex 从 1 开始。不排序时各页之间的顺序没有保证，翻页请用 <see cref="QueryByPageOrderBy{T}"/>。
    /// </summary>
    public FTask<List<T>> QueryByPage<T>(FilterDefinition<RawBsonDocument> filter, int pageIndex, int pageSize, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return ToList<T>(Find<T>(filter, null, true, pageIndex, RequirePageSize(pageSize), collection), isDeserialize);
    }

    /// <summary>
    /// 按 orderBy 字段排序后分页查询。pageIndex 从 1 开始。
    /// </summary>
    public FTask<List<T>> QueryByPageOrderBy<T>(FilterDefinition<RawBsonDocument> filter, int pageIndex, int pageSize, string orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return ToList<T>(Find<T>(filter, orderBy ?? throw new ArgumentNullException(nameof(orderBy)), isAscending, pageIndex, RequirePageSize(pageSize), collection), isDeserialize);
    }

    /// <summary>
    /// 分页查询，同时返回满足条件的总数。orderBy 为 null 时不排序。
    /// </summary>
    public async FTask<(long Count, List<T> Entities)> QueryCountAndByPage<T>(FilterDefinition<RawBsonDocument> filter, int pageIndex, int pageSize, string orderBy = null, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        var find = Find<T>(filter, orderBy, isAscending, pageIndex, RequirePageSize(pageSize), collection);
        var count = await Count<T>(filter, collection);
        return (count, await ToList<T>(find, isDeserialize));
    }

    private static int RequirePageSize(int pageSize)
    {
        return pageSize > 0 ? pageSize : throw new ArgumentOutOfRangeException(nameof(pageSize), $"pageSize must be positive, got {pageSize}");
    }

    /// <summary>
    /// 满足条件的第一个实体，没有时返回 null。
    /// </summary>
    public async FTask<T> First<T>(FilterDefinition<RawBsonDocument> filter, bool isDeserialize = false, string collection = null) where T : Entity
    {
        using var document = await Find<T>(filter, null, true, 0, 0, collection).FirstOrDefaultAsync();
        return document == null ? null : Bind<T>(document, isDeserialize);
    }

    /// <summary>
    /// 只取指定的字段，其余字段保持默认值，用来减少传输量。字段名是保存时的名字；要带上组件就把 "_c" 也列进去。
    /// 注意：这样查出来的实体是不完整的，不要再 Save 回去，否则没取的字段会被默认值覆盖。
    /// </summary>
    public FTask<List<T>> QueryFields<T>(FilterDefinition<RawBsonDocument> filter, string[] fields, bool isDeserialize = false, string collection = null) where T : Entity
    {
        // _t 必须带上，否则不知道记录是什么类型；_id 驱动默认就带。
        var projection = Builders<RawBsonDocument>.Projection.Include("_t");

        foreach (var field in fields ?? throw new ArgumentNullException(nameof(fields)))
        {
            projection = projection.Include(field);
        }

        return ToList<T>(Find<T>(filter, null, true, 0, 0, collection).Project<RawBsonDocument>(projection), isDeserialize);
    }

    /// <summary>
    /// 满足条件的记录里某个数值字段的总和。没有记录时是 0；字段是小数时结果取整。
    /// </summary>
    public async FTask<long> Sum<T>(FilterDefinition<RawBsonDocument> filter, string field, string collection = null) where T : Entity
    {
        var group = new BsonDocument { { "_id", BsonNull.Value }, { "Result", new BsonDocument("$sum", "$" + (field ?? throw new ArgumentNullException(nameof(field)))) } };
        var result = await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).Aggregate().Match(filter ?? FilterDefinition<RawBsonDocument>.Empty).Group(group).FirstOrDefaultAsync();
        return result == null ? 0 : result["Result"].ToInt64();
    }

    /// <summary>
    /// 满足条件的记录数。
    /// </summary>
    public async FTask<long> Count<T>(FilterDefinition<RawBsonDocument> filter, string collection = null) where T : Entity
    {
        return await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).CountDocumentsAsync(filter ?? FilterDefinition<RawBsonDocument>.Empty);
    }

    /// <summary>
    /// 是否存在满足条件的记录。
    /// </summary>
    public async FTask<bool> Exist<T>(FilterDefinition<RawBsonDocument> filter, string collection = null) where T : Entity
    {
        return await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).CountDocumentsAsync(filter ?? FilterDefinition<RawBsonDocument>.Empty, new CountOptions { Limit = 1 }) > 0;
    }

    /// <summary>
    /// 删除满足条件的全部记录，返回删掉的条数。为了避免误删整个集合，filter 不能为 null。
    /// </summary>
    public async FTask<long> Remove<T>(FilterDefinition<RawBsonDocument> filter, string collection = null) where T : Entity
    {
        return (await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).DeleteManyAsync(filter ?? throw new ArgumentNullException(nameof(filter)))).DeletedCount;
    }

    /// <summary>
    /// 一次新增多个实体，放进同一个集合（不传 collection 时用 T 的名字）。其中有 Id 已经存在的会抛出异常，排在它前面的已经写入。
    /// </summary>
    public async FTask InsertBatch<T>(IEnumerable<T> entities, string collection = null) where T : Entity
    {
        collection ??= SeparateTableExtensions.CollectionName(typeof(T));
        var documents = new List<RawBsonDocument>();

        // 和 Save 一样，调用时立刻取数据。
        foreach (var entity in entities ?? throw new ArgumentNullException(nameof(entities)))
        {
            CollectionName(entity, collection);
            documents.Add(ToDocument(entity));
        }

        if (documents.Count > 0)
        {
            await GetCollection(collection).InsertManyAsync(documents);
        }
    }

    /// <summary>
    /// 为每个字段各建一个升序索引。索引已经存在时什么都不做。
    /// </summary>
    public async FTask CreateIndex<T>(params string[] fields) where T : Entity
    {
        foreach (var field in fields ?? throw new ArgumentNullException(nameof(fields)))
        {
            await CreateIndex<T>(Builders<RawBsonDocument>.IndexKeys.Ascending(field));
        }
    }

    /// <summary>
    /// 建一个索引：keys 用 Builders&lt;RawBsonDocument&gt;.IndexKeys 来写（降序、联合索引等），options 里可以指定唯一、过期时间等。
    /// </summary>
    public async FTask CreateIndex<T>(IndexKeysDefinition<RawBsonDocument> keys, CreateIndexOptions options = null, string collection = null) where T : Entity
    {
        await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).Indexes.CreateOneAsync(new CreateIndexModel<RawBsonDocument>(keys ?? throw new ArgumentNullException(nameof(keys)), options));
    }

    #endregion

    #region 按 Lambda 条件

    // 和上面一组方法一一对应，条件写成 Lambda：database.Query<Role>(d => d.Level > 10 && d.Name == name)。
    // 能写什么见 MongoFilter。排序的字段名可以用 MongoFilter.Field<Role>(d => d.Exp) 得到。

    public static FilterDefinition<RawBsonDocument> Where<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter) where T : Entity => MongoFilter.Where(filter);

    public FTask<List<T>> Query<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return Query<T>(Where(filter), isDeserialize, collection);
    }

    public FTask<List<T>> QueryOrderBy<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryOrderBy<T>(Where(filter), orderBy, isAscending, isDeserialize, collection);
    }

    /// <summary>
    /// 排序字段也用 Lambda 指定：database.QueryOrderBy&lt;Role&gt;(d => d.Level > 10, d => d.Exp)。
    /// </summary>
    public FTask<List<T>> QueryOrderBy<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, System.Linq.Expressions.Expression<Func<T, object>> orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryOrderBy<T>(Where(filter), MongoFilter.Field(orderBy), isAscending, isDeserialize, collection);
    }

    public FTask<List<T>> QueryByPageOrderBy<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, int pageIndex, int pageSize, System.Linq.Expressions.Expression<Func<T, object>> orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryByPageOrderBy<T>(Where(filter), pageIndex, pageSize, MongoFilter.Field(orderBy), isAscending, isDeserialize, collection);
    }

    public FTask<List<T>> QueryFields<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string[] fields, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryFields<T>(Where(filter), fields, isDeserialize, collection);
    }

    public FTask<long> Sum<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, System.Linq.Expressions.Expression<Func<T, object>> field, string collection = null) where T : Entity
    {
        return Sum<T>(Where(filter), MongoFilter.Field(field), collection);
    }

    public FTask<List<T>> QueryByPage<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, int pageIndex, int pageSize, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryByPage<T>(Where(filter), pageIndex, pageSize, isDeserialize, collection);
    }

    public FTask<List<T>> QueryByPageOrderBy<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, int pageIndex, int pageSize, string orderBy, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryByPageOrderBy<T>(Where(filter), pageIndex, pageSize, orderBy, isAscending, isDeserialize, collection);
    }

    public FTask<(long Count, List<T> Entities)> QueryCountAndByPage<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, int pageIndex, int pageSize, string orderBy = null, bool isAscending = true, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return QueryCountAndByPage<T>(Where(filter), pageIndex, pageSize, orderBy, isAscending, isDeserialize, collection);
    }

    public FTask<T> First<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, bool isDeserialize = false, string collection = null) where T : Entity
    {
        return First<T>(Where(filter), isDeserialize, collection);
    }

    public FTask<long> Count<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string collection = null) where T : Entity
    {
        return Count<T>(Where(filter), collection);
    }

    public FTask<bool> Exist<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string collection = null) where T : Entity
    {
        return Exist<T>(Where(filter), collection);
    }

    public FTask<long> Remove<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string collection = null) where T : Entity
    {
        return Remove<T>(Where(filter), collection);
    }

    #endregion

    #region 普通对象（不是 Entity）

    private MongoDocumentCollection<T> Objects<T>(string collection) where T : class => new(_database, collection);

    public FTask SaveObject<T>(T obj, string collection = null) where T : class => Objects<T>(collection).Save(obj);

    public FTask InsertObject<T>(T obj, string collection = null) where T : class => Objects<T>(collection).Insert(obj);

    public FTask InsertObjects<T>(IEnumerable<T> objects, string collection = null) where T : class => Objects<T>(collection).InsertBatch(objects);

    public FTask<T> QueryObject<T>(object id, string collection = null) where T : class => Objects<T>(collection).Query(id);

    public FTask<List<T>> QueryObjects<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, System.Linq.Expressions.Expression<Func<T, object>> orderBy = null, bool isAscending = true, int pageIndex = 0, int pageSize = 0, string collection = null) where T : class
    {
        return Objects<T>(collection).Query(filter, orderBy, isAscending, pageIndex, pageSize);
    }

    public FTask<T> FirstObject<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string collection = null) where T : class => Objects<T>(collection).First(filter);

    public FTask<long> CountObjects<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter = null, string collection = null) where T : class => Objects<T>(collection).Count(filter);

    public FTask<bool> ExistObject<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string collection = null) where T : class => Objects<T>(collection).Exist(filter);

    public FTask<bool> RemoveObject<T>(object id, string collection = null) where T : class => Objects<T>(collection).Remove(id);

    public FTask<long> RemoveObjects<T>(System.Linq.Expressions.Expression<Func<T, bool>> filter, string collection = null) where T : class => Objects<T>(collection).Remove(filter);

    #endregion

    private T Bind<T>(RawBsonDocument document, bool isDeserialize) where T : Entity
    {
        var entity = ToEntity(document);

        if (entity is not T typed)
        {
            throw new InvalidCastException($"The record holds {entity.Factory.TypeName}, not {typeof(T).FullName}");
        }

        if (isDeserialize)
        {
            typed.Deserialize(_scene);
        }

        return typed;
    }

    public async FTask<bool> Exist<T>(long id, string collection = null) where T : Entity
    {
        return await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).CountDocumentsAsync(IdFilter(id), new CountOptions { Limit = 1 }) > 0;
    }

    public async FTask<long> Count<T>(string collection = null) where T : Entity
    {
        return await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).CountDocumentsAsync(new BsonDocument());
    }

    public async FTask<bool> Remove<T>(long id, string collection = null) where T : Entity
    {
        using (await _lock.Wait(id))
        {
            return (await GetCollection(collection ?? SeparateTableExtensions.CollectionName(typeof(T))).DeleteOneAsync(IdFilter(id))).DeletedCount > 0;
        }
    }

    public void Dispose()
    {
        var client = _client;
        var coroutineLock = _lock;
        _scene = null;
        _client = null;
        _database = null;
        _lock = null;

        try
        {
            coroutineLock?.Dispose();
        }
        finally
        {
            client?.Dispose();
        }
    }
}
