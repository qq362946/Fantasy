using Microsoft.CodeAnalysis;

namespace Fantasy.SourceGenerator.Common;

public static class CompilationHelper
{
    /// <summary>
    /// 检查程序集是否显式禁用了 Source Generator
    /// 通过检查是否标注了 [assembly: DisableSourceGenerator] 属性
    /// </summary>
    public static bool IsSourceGeneratorDisabled(Compilation compilation)
    {
        // 获取 DisableSourceGeneratorAttribute 类型
        var disableAttribute = compilation.GetTypeByMetadataName("Fantasy.SourceGenerator.DisableSourceGeneratorAttribute");
        if (disableAttribute == null)
        {
            return false;
        }

        // 检查程序集级别的属性
        foreach (var attribute in compilation.Assembly.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, disableAttribute))
            {
                return true;
            }
        }

        return false;
    }
    
    /// <summary>
    /// 检查是否定义了 Fantasy 框架的预编译符号
    /// 只有定义了 FANTASY 的项目才会生成代码
    /// </summary>
    public static bool HasFantasyDefine(Compilation compilation)
    {
        // 遍历所有语法树的预处理符号
        foreach (var tree in compilation.SyntaxTrees)
        {
            var defines = tree.Options.PreprocessorSymbolNames;
            if (defines.Contains("FANTASY"))
            {
                return true;
            }
        }

        return false;
    }
}