namespace Fantasy.Entitas;

/// <summary>
/// 分表：标在一个组件上，表示它保存到数据库时不和父实体放在同一条记录里，而是单独存进自己的集合，Id 和父实体相同。
/// 适合体积大、变化频繁的组件（背包、任务等）：可以只保存这一个组件，不用把整个实体重写一遍。
/// </summary>
/// <remarks>
/// 组件必须同时标 [EntitySerialize(Database = true)]，并且不能是 IMultiComponent（它要和父实体共用 Id），否则编译报错。
/// 保存和加载用 IDatabase 上的 SaveWithSeparateTables / QueryWithSeparateTables / LoadSeparateTables；
/// 只保存这一个组件用普通的 Save(component)，它会自动存进这里指定的集合。
/// 由源码生成器在编译期读取，运行时没有反射。
/// </remarks>
/// <param name="rootType">它是谁的组件：加载这个类型（或它的子类）的实体时，会把这个组件一起加载回来。</param>
/// <param name="collectionName">保存到哪个集合。</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SeparateTableAttribute(Type rootType, string collectionName) : System.Attribute
{
    public Type RootType { get; } = rootType;

    public string CollectionName { get; } = collectionName;
}
