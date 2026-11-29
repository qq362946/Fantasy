using Fantasy.Collections;
using Fantasy.Entitas;
using Fantasy.Tasks;

namespace Fantasy.Database;

/// <summary>
/// 分表（<see cref="SeparateTableAttribute"/>）的保存和加载。只用到 <see cref="IDatabase"/> 的按 Id 操作，和具体的数据库无关。
/// </summary>
public static class SeparateTableExtensions
{
    /// <summary>
    /// 一个实体类型默认存进哪个集合：标了 [SeparateTable] 的用它指定的集合，其他的用类型名。
    /// </summary>
    public static string CollectionName(Type type)
    {
        return EntityFactory.TryGet(type, out var factory) && factory.SeparateTable != null ? factory.SeparateTable : type.Name;
    }

    /// <summary>
    /// 保存一个实体，以及它身上所有标了 [SeparateTable] 的组件：实体存进自己的集合，每个分表组件存进各自的集合。
    /// 调用时立刻取全部数据。这几次保存不是一个事务：中途失败时，排在前面的已经写入。
    /// </summary>
    public static async FTask SaveWithSeparateTables(this IDatabase database, Entity entity)
    {
        // 先全部发起再等待：每个 Save 一进去就取数据，这样存下来的是同一时刻的实体和组件。
        using var collectionObject = ListPool<FTask>.Rent(out var saves);
        saves.Add(database.Save(entity));

        foreach (var component in entity.Components)
        {
            if (component.Factory.SeparateTable != null)
            {
                saves.Add(database.Save(component));
            }
        }

        // 一个失败了也要等其余的结束，不留下没人等的任务；最后抛出第一个错误。
        Exception error = null;

        foreach (var save in saves)
        {
            try
            {
                await save;
            }
            catch (Exception e)
            {
                error ??= e;
            }
        }

        if (error != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        }
    }

    /// <summary>
    /// 按 Id 查询一个实体，并把它的分表组件一起加载回来。实体不存在时返回 null。
    /// isDeserialize 为 true 时把实体连同组件接入当前 Scene。
    /// </summary>
    public static async FTask<T> QueryWithSeparateTables<T>(this IDatabase database, Scene scene, UInt128 id, bool isDeserialize = false) where T : Entity
    {
        var entity = await database.Query<T>(id);

        if (entity == null)
        {
            return null;
        }

        await database.LoadSeparateTables(entity);

        if (isDeserialize)
        {
            entity.Deserialize(scene);
        }

        return entity;
    }

    /// <summary>
    /// 把一个实体的分表组件从数据库加载回来挂到它身上。实体身上已经有的组件不会重新加载。
    /// 实体已经在 Scene 里时，加载回来的组件也会接入 Scene；实体还没有接入时，等它 Deserialize(scene) 时一起接入。
    /// </summary>
    public static async FTask LoadSeparateTables(this IDatabase database, Entity entity)
    {
        var id = entity.Id;

        foreach (var factory in EntityFactory.SeparateTablesOf(entity.Factory.Type))
        {
            if (entity.GetComponent(factory.Type) != null)
            {
                continue;
            }

            var component = await database.Query<Entity>(id, false, factory.SeparateTable);

            // 等待期间实体可能被销毁，或者别处已经挂上了这个组件。
            if (component == null || entity.Id != id || entity.GetComponent(factory.Type) != null)
            {
                continue;
            }

            if (!entity.AttachLoaded(component))
            {
                continue;
            }

            if (!entity.IsDisposed)
            {
                component.Deserialize(entity.Scene);
            }
        }
    }

    /// <summary>
    /// 按 Id 删除一个实体和它所有的分表记录，返回实体本身是否被删掉。
    /// </summary>
    public static async FTask<bool> RemoveWithSeparateTables<T>(this IDatabase database, UInt128 id) where T : Entity
    {
        var removed = await database.Remove<T>(id);

        foreach (var factory in EntityFactory.SeparateTablesOf(typeof(T)))
        {
            await database.Remove<Entity>(id, factory.SeparateTable);
        }

        return removed;
    }
}
