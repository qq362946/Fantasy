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
    }
}