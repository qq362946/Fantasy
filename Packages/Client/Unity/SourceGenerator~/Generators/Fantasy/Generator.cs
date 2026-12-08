using Fantasy.SourceGenerator.Generators;
using Microsoft.CodeAnalysis;

namespace Fantasy;

[Generator]
public sealed class Generator : IIncrementalGenerator
{
#if FANTASY_ROSLYN38
    public override void Initialize(IncrementalGeneratorInitializationContext context)
#else
    public void Initialize(IncrementalGeneratorInitializationContext context)
#endif
    {
        _ = new AssemblyInitializerGenerator(context);
        _ = new NetworkProtocolGenerator(context);
        _ = new MessageHandlerGenerator(context);
    }
}