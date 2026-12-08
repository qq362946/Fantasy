using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.CodeAnalysis;

// Unity 2021 loads classic generators. Keep the same transforms and outputs as the incremental pipeline.
public abstract class IIncrementalGenerator : ISourceGenerator
{
    private IncrementalGeneratorInitializationContext _pipeline;

    public abstract void Initialize(IncrementalGeneratorInitializationContext context);

    void ISourceGenerator.Initialize(GeneratorInitializationContext context)
    {
        _pipeline = new IncrementalGeneratorInitializationContext();
        Initialize(_pipeline);
    }

    void ISourceGenerator.Execute(GeneratorExecutionContext context)
    {
        _pipeline.Execute(context);
    }
}

public sealed class IncrementalGeneratorInitializationContext
{
    private readonly List<Action<GeneratorExecutionContext>> _outputs = new();

    internal IncrementalValueProvider<Compilation> CompilationProvider { get; } = new(context => context.Compilation);

    internal SyntaxValueProvider SyntaxProvider { get; } = new();

    internal void RegisterSourceOutput<T>(IncrementalValueProvider<T> source, Action<SourceProductionContext, T> emit)
    {
        _outputs.Add(context => emit(new SourceProductionContext(context), source.Evaluate(context)));
    }

    internal void RegisterSourceOutput<T>(IncrementalValuesProvider<T> source, Action<SourceProductionContext, T> emit)
    {
        _outputs.Add(context =>
        {
            var output = new SourceProductionContext(context);
            foreach (var value in source.Evaluate(context))
            {
                emit(output, value);
            }
        });
    }

    internal void Execute(GeneratorExecutionContext context)
    {
        foreach (var output in _outputs)
        {
            output(context);
        }
    }
}

internal sealed class IncrementalValueProvider<T>(Func<GeneratorExecutionContext, T> evaluate)
{
    internal T Evaluate(GeneratorExecutionContext context) => evaluate(context);

    internal IncrementalValueProvider<TResult> Select<TResult>(Func<T, CancellationToken, TResult> transform) =>
        new(context => transform(Evaluate(context), context.CancellationToken));

    internal IncrementalValueProvider<(T Left, TOther Right)> Combine<TOther>(IncrementalValueProvider<TOther> other) =>
        new(context => (Evaluate(context), other.Evaluate(context)));
}

internal sealed class IncrementalValuesProvider<T>(Func<GeneratorExecutionContext, IEnumerable<T>> evaluate)
{
    internal IEnumerable<T> Evaluate(GeneratorExecutionContext context) => evaluate(context);

    internal IncrementalValueProvider<ImmutableArray<T>> Collect() =>
        new(context => Evaluate(context).ToImmutableArray());

    internal IncrementalValuesProvider<(T Left, TOther Right)> Combine<TOther>(IncrementalValueProvider<TOther> other) =>
        new(context => Evaluate(context).Select(value => (value, other.Evaluate(context))));
}

internal sealed class SyntaxValueProvider
{
    internal IncrementalValuesProvider<T> ForAttributeWithMetadataName<T>(
        string metadataName,
        Func<SyntaxNode, CancellationToken, bool> predicate,
        Func<GeneratorAttributeSyntaxContext, CancellationToken, T> transform)
    {
        return new(context => FindMatches(context, metadataName, predicate, transform));
    }

    private static IEnumerable<T> FindMatches<T>(
        GeneratorExecutionContext context,
        string metadataName,
        Func<SyntaxNode, CancellationToken, bool> predicate,
        Func<GeneratorAttributeSyntaxContext, CancellationToken, T> transform)
    {
        var cancellationToken = context.CancellationToken;
        foreach (var tree in context.Compilation.SyntaxTrees)
        {
            var model = context.Compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (node.AttributeLists.Count == 0 || !predicate(node, cancellationToken))
                {
                    continue;
                }

                var symbol = model.GetDeclaredSymbol(node, cancellationToken);
                var attributes = symbol?.GetAttributes()
                    .Where(attribute => attribute.AttributeClass?.ToDisplayString() == metadataName &&
                                        attribute.ApplicationSyntaxReference is { } syntax &&
                                        syntax.SyntaxTree == tree && node.Span.Contains(syntax.Span))
                    .ToImmutableArray() ?? ImmutableArray<AttributeData>.Empty;

                if (!attributes.IsEmpty)
                {
                    yield return transform(new GeneratorAttributeSyntaxContext(symbol, model, attributes), cancellationToken);
                }
            }
        }
    }
}

internal readonly record struct GeneratorAttributeSyntaxContext(
    ISymbol TargetSymbol, SemanticModel SemanticModel, ImmutableArray<AttributeData> Attributes);

internal readonly struct SourceProductionContext(GeneratorExecutionContext context)
{
    internal CancellationToken CancellationToken => context.CancellationToken;
    internal void AddSource(string hintName, string text) =>
        AddSource(hintName, SourceText.From(text, System.Text.Encoding.UTF8));
    internal void AddSource(string hintName, SourceText text) => context.AddSource(hintName, text);
    internal void ReportDiagnostic(Diagnostic diagnostic) => context.ReportDiagnostic(diagnostic);
}
