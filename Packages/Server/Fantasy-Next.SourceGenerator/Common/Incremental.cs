using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Fantasy.SourceGenerator.Common;

// 增量管线里传递的数据必须能按值比较：两次编译算出来的值相等时，后面的步骤（生成代码）直接用缓存。
// 所以管线里不能传 Compilation、符号（ISymbol）和 Location：它们每次编译都是新对象，永远不相等。

/// <summary>
/// 生成器需要的程序集信息：从 Compilation 里只取出这几个稳定的值，改代码时它们不变，生成步骤就不会重跑。
/// </summary>
internal sealed record AssemblyInfo(bool Enabled, string Name, bool HasSourceGenerator, bool HasEntitySystem, bool HasCollectible)
{
    public static IncrementalValueProvider<AssemblyInfo> Provider(IncrementalGeneratorInitializationContext context)
    {
        return context.CompilationProvider.Select(static (compilation, _) => new AssemblyInfo(
            !CompilationHelper.IsSourceGeneratorDisabled(compilation) && CompilationHelper.HasFantasyDefine(compilation),
            compilation.AssemblyName,
            compilation.GetTypeByMetadataName("Fantasy.Assembly.ISourceGenerator") != null,
            compilation.GetTypeByMetadataName("Fantasy.Assembly.IEntitySystemRegistrar") != null,
            compilation.GetTypeByMetadataName("Fantasy.Assembly.ICollectibleRegistrar") != null));
    }

    /// <summary>
    /// 和 Compilation 上的同名扩展方法规则一致：生成的类名带程序集前缀，避免重名。
    /// </summary>
    public string GetAssemblyName(string flag, out string assemblyName, out string replaceAssemblyName)
    {
        return RoslynExtensions.GetAssemblyName(Name, flag, out assemblyName, out replaceAssemblyName);
    }
}

/// <summary>
/// 可以按值比较的位置，报错时再还原成 Location。
/// </summary>
internal sealed record LocationInfo(string Path, TextSpan Span, LinePositionSpan LineSpan)
{
    public static LocationInfo From(Location location)
    {
        return location is { IsInSource: true } ? new LocationInfo(location.SourceTree!.FilePath, location.SourceSpan, location.GetLineSpan().Span) : null;
    }

    public Location ToLocation() => Location.Create(Path, Span, LineSpan);
}

internal static class IncrementalExtensions
{
    /// <summary>
    /// 和 Collect 一样，但按内容比较：ImmutableArray 默认按引用比较，每次都会被当成变了。
    /// </summary>
    public static IncrementalValueProvider<ImmutableArray<T>> CollectByValue<T>(this IncrementalValuesProvider<T> source)
    {
        return source.Collect().WithComparer(ArrayComparer<T>.Instance);
    }

    private sealed class ArrayComparer<T> : IEqualityComparer<ImmutableArray<T>>
    {
        public static readonly ArrayComparer<T> Instance = new();

        public bool Equals(ImmutableArray<T> x, ImmutableArray<T> y) => x.SequenceEqual(y);

        public int GetHashCode(ImmutableArray<T> array) => array.Length;
    }
}
