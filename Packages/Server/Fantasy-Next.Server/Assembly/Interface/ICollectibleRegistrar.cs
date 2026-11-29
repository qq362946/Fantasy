namespace Fantasy.Assembly;

/// <summary>
/// 由源码生成器自动实现：记录当前程序集里标记了 <see cref="CollectibleAttribute"/> 的全部非抽象类。
/// 两个数组按下标一一对应。
/// </summary>
public interface ICollectibleRegistrar : ISourceGenerator
{
    /// <summary>
    /// 就是或者继承、实现了 baseType 的全部类在数组里的下标，不区分 Scene。
    /// </summary>
    int[] GetIndices(RuntimeTypeHandle baseType);

    /// <summary>
    /// 适用于指定 Scene、并且就是或者继承、实现了 baseType 的类在数组里的下标；
    /// 包含未标注 Scene 的类，scene 为 null 或未知时只有它们。
    /// </summary>
    int[] GetIndices(RuntimeTypeHandle baseType, string scene);

    /// <summary>
    /// 每一条对应的类型。
    /// </summary>
    RuntimeTypeHandle[] TypeHandles();

    /// <summary>
    /// 每一条对应的创建委托；类型没有可访问的无参构造函数时为 null。
    /// </summary>
    Func<object>[] Factories();
}
