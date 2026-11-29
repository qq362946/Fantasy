using Fantasy.Entitas;

namespace Fantasy.Assembly;

public interface IEntitySystemRegistrar : ISourceGenerator
{
    /// <summary>
    /// 每个系统处理的实体类型，和 <see cref="Systems"/> 按下标一一对应。
    /// </summary>
    RuntimeTypeHandle[] EntityTypeHandles();

    IEntitySystem[] Systems();

    /// <summary>
    /// 这个程序集里全部可以创建的实体类型，和 <see cref="Factories"/> 按下标一一对应。
    /// </summary>
    RuntimeTypeHandle[] FactoryTypeHandles();

    EntityFactory[] Factories();
}
