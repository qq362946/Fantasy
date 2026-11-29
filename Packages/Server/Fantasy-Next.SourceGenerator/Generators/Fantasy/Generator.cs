using Fantasy.SourceGenerator.Generators;
using Microsoft.CodeAnalysis;

namespace Fantasy;

[Generator]
public sealed class Generator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        _ = new AssemblyInitializerGenerator(context);
        _ = new NetworkProtocolGenerator(context);
        _ = new MessageHandlerGenerator(context);
        _ = new EventGenerator(context);
        _ = new EntitySystemGenerator(context);
        _ = new CollectibleGenerator(context);
    }
}

/// <summary>
/// 实体的 Bson 读写代码。单独一个生成器：IDE 按生成器分组显示生成的文件，这样它们不和各个注册器混在一起。
/// </summary>
[Generator]
public sealed class EntityBsonGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        EntitySystemGenerator.RegisterBson(context);
    }
}
