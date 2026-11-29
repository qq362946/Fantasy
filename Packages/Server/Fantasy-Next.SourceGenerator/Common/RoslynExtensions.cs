using Microsoft.CodeAnalysis;

namespace Fantasy.SourceGenerator.Common;

/// <summary>
/// Roslyn 相关的扩展方法
/// </summary>
internal static class RoslynExtensions
{
    /// <summary>
    /// 获取类型的完全限定名（包括命名空间）
    /// </summary>
    public static string GetFullName(this ITypeSymbol typeSymbol, bool includeGlobal = true)
    {
        var format = SymbolDisplayFormat.FullyQualifiedFormat;

        return typeSymbol.ToDisplayString(
            includeGlobal
                ? format
                : format.WithGlobalNamespaceStyle(
                    SymbolDisplayGlobalNamespaceStyle.Omitted));
    }
    
    /// <summary>
    /// 获取类型的完全限定名（包括命名空间）
    /// </summary>
    public static string GetFullName(this ISymbol symbol, bool includeGlobal = true)
    {
        var format = SymbolDisplayFormat.FullyQualifiedFormat;

        return symbol.ToDisplayString(
            includeGlobal
                ? format
                : format.WithGlobalNamespaceStyle(
                    SymbolDisplayGlobalNamespaceStyle.Omitted));
    }
    
    /// <summary>
    /// 获取一个根据当前程序集加指定flag的名字
    /// </summary>
    /// <param name="compilation"></param>
    /// <param name="flag"></param>
    /// <param name="assemblyName"></param>
    /// <param name="replaceAssemblyName"></param>
    /// <returns></returns>
    public static string GetAssemblyName(this Compilation compilation, string flag, out string assemblyName,
        out string replaceAssemblyName)
    {
        return GetAssemblyName(compilation.AssemblyName, flag, out assemblyName, out replaceAssemblyName);
    }

    public static string GetAssemblyName(string name, string flag, out string assemblyName, out string replaceAssemblyName)
    {
        assemblyName = string.IsNullOrWhiteSpace(name) ? "Unknown" : name;
        replaceAssemblyName = assemblyName.Replace("-", "_").Replace(".", "_");

        // 确保返回的类名始终有程序集前缀，避免生成重复的类名
        if (string.IsNullOrWhiteSpace(replaceAssemblyName))
        {
            replaceAssemblyName = "Unknown";
        }

        return $"{replaceAssemblyName}_{flag}";
    }
    
    /// <summary>
    /// 转换为驼峰命名
    /// </summary>
    public static string ToCamelCase(this string name)
    {
        if (string.IsNullOrEmpty(name) || char.IsLower(name[0]))
        {
            return name;
        }

        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }
}