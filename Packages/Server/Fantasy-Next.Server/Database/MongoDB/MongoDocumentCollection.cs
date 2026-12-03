using System.Linq.Expressions;
using Fantasy.Entitas;
using Fantasy.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace Fantasy.Database;

/// <summary>
/// MongoDatabase 的 SaveObject / QueryObjects 等方法的实现：MongoDB 上存普通对象的一个集合。
/// 序列化和 Lambda 的翻译都交给驱动（反射），所以不支持 Native AOT。
/// </summary>
internal sealed class MongoDocumentCollection<T> where T : class
{
    // 读：驱动在它自己的线程上反序列化出新对象，不碰 Scene 里已有的对象。
    private readonly IMongoCollection<T> _typed;
    // 写：对象在 Scene 线程上先变成 BsonDocument 再交给驱动，驱动在别的线程上工作时不会读到改了一半的对象。
    private readonly IMongoCollection<BsonDocument> _raw;

    public string Name { get; }

    internal MongoDocumentCollection(IMongoDatabase database, string collection)
    {
        if (typeof(Entity).IsAssignableFrom(typeof(T)))
        {
            throw new InvalidOperationException($"{typeof(T).Name} is an Entity, use the Entity methods of IDatabase (Save, Query ...) instead of the Object ones");
        }

        Name = collection ?? typeof(T).Name;
        _typed = database.GetCollection<T>(Name);
        _raw = database.GetCollection<BsonDocument>(Name);
    }

    // 取对象当前的数据。和驱动自己插入时一样，主键还是空的（比如没赋值的 ObjectId）就先生成一个。
    private BsonDocument Snapshot(T document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (BsonSerializer.LookupSerializer<T>() is IBsonIdProvider provider && provider.GetDocumentId(document, out var id, out _, out var generator) && generator != null && generator.IsEmpty(id))
        {
            provider.SetDocumentId(document, generator.GenerateId(_typed, document));
        }

        var snapshot = document.ToBsonDocument();
        return snapshot.Contains("_id") ? snapshot : throw NoId();
    }

    private static InvalidOperationException NoId()
    {
        return new InvalidOperationException($"{typeof(T).Name} has no primary key: add a member named Id or mark one with [BsonId]");
    }

    // 用主键成员自己的序列化器来写，这样 [BsonRepresentation] 之类的设置也和库里存的对得上。
    private static BsonDocument IdFilter(object id)
    {
        var member = BsonClassMap.LookupClassMap(typeof(T)).IdMemberMap ?? throw NoId();

        // Query(1) 而主键是 long 时，装箱的 int 不能直接当 long 用。
        if (id is IConvertible && member.MemberType.IsPrimitive)
        {
            id = Convert.ChangeType(id, member.MemberType);
        }

        var filter = new BsonDocument();

        using (var writer = new BsonDocumentWriter(filter))
        {
            writer.WriteStartDocument();
            writer.WriteName("_id");
            member.GetSerializer().Serialize(BsonSerializationContext.CreateRoot(writer), id);
            writer.WriteEndDocument();
        }

        return filter;
    }

    public async FTask Save(T document)
    {
        var snapshot = Snapshot(document);
        await _raw.ReplaceOneAsync(new BsonDocument("_id", snapshot["_id"]), snapshot, new ReplaceOptions { IsUpsert = true });
    }

    public async FTask Insert(T document)
    {
        await _raw.InsertOneAsync(Snapshot(document));
    }

    public async FTask InsertBatch(IEnumerable<T> documents)
    {
        var snapshots = (documents ?? throw new ArgumentNullException(nameof(documents))).Select(Snapshot).ToList();

        if (snapshots.Count > 0)
        {
            await _raw.InsertManyAsync(snapshots);
        }
    }

    public async FTask<T> Query(object id)
    {
        return await _typed.Find(IdFilter(id)).FirstOrDefaultAsync();
    }

    public async FTask<List<T>> Query(Expression<Func<T, bool>> filter, Expression<Func<T, object>> orderBy = null, bool isAscending = true, int pageIndex = 0, int pageSize = 0)
    {
        if (pageSize < 0 || pageSize > 0 && pageIndex < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"pageIndex starts at 1 and pageSize must not be negative, got pageIndex {pageIndex}, pageSize {pageSize}");
        }

        var find = _typed.Find(filter ?? throw new ArgumentNullException(nameof(filter)));

        if (orderBy != null)
        {
            find = find.Sort(isAscending ? Builders<T>.Sort.Ascending(orderBy) : Builders<T>.Sort.Descending(orderBy));
        }

        if (pageSize > 0)
        {
            // 用 long 算再检查：页码很大时 int 乘法会溢出成负数。
            find = find.Skip(checked((int)((long)(pageIndex - 1) * pageSize))).Limit(pageSize);
        }

        return await find.ToListAsync();
    }

    public async FTask<T> First(Expression<Func<T, bool>> filter)
    {
        return await _typed.Find(filter ?? throw new ArgumentNullException(nameof(filter))).FirstOrDefaultAsync();
    }

    public async FTask<long> Count(Expression<Func<T, bool>> filter = null)
    {
        return await _typed.CountDocumentsAsync(filter == null ? FilterDefinition<T>.Empty : filter);
    }

    public async FTask<bool> Exist(Expression<Func<T, bool>> filter)
    {
        return await _typed.CountDocumentsAsync(filter ?? throw new ArgumentNullException(nameof(filter)), new CountOptions { Limit = 1 }) > 0;
    }

    public async FTask<bool> Remove(object id)
    {
        return (await _typed.DeleteOneAsync(IdFilter(id))).DeletedCount > 0;
    }

    public async FTask<long> Remove(Expression<Func<T, bool>> filter)
    {
        return (await _typed.DeleteManyAsync(filter ?? throw new ArgumentNullException(nameof(filter)))).DeletedCount;
    }
}
