namespace Fantasy.Entitas;

/// <summary>
/// 标注一个实体支持哪些序列化用途，每个参数代表一种，互相独立；没有标注的实体不跟随任何序列化（只在运行时存在）。
/// 标在具体的实体类上，不会被子类继承。由源码生成器在编译期读取，运行时没有反射。
/// </summary>
/// <remarks>
/// 至少要打开一个参数，否则编译报错。
/// <see cref="MemoryPack"/> 和 <see cref="Transfer"/> 都要求类型标 [MemoryPackable] 并声明为 partial，否则编译报错；
/// <see cref="Database"/> 没有这个要求。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EntitySerializeAttribute : System.Attribute
{
    /// <summary>
    /// 是否支持用 MemoryPack 序列化（MemoryPackSerializer.Serialize&lt;Entity&gt;）；作为组件时跟随父实体一起序列化。
    /// 运行时用 Entity.IsSerializable 查询。
    /// </summary>
    public bool MemoryPack { get; set; }

    /// <summary>
    /// 是否参与传送：Terminus 传送时把绑定的实体带到新 Scene；作为组件时跟随父实体一起带走。
    /// 父实体不参与传送时，它下面的组件即使标了也不会被带走。运行时用 Entity.IsTransferable 查询。
    /// </summary>
    public bool Transfer { get; set; }

    /// <summary>
    /// 是否支持保存到数据库。不要求 [MemoryPackable]。运行时用 Entity.IsPersistable 查询。
    /// </summary>
    public bool Database { get; set; }
}
