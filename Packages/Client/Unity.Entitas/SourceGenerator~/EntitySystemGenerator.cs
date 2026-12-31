using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Item = System.ValueTuple<bool, string, string>;

namespace Fantasy.Entitas.SourceGenerator;

/// <summary>
/// 为每个程序集生成一个 XXX_EntitySystemRegistrar：里面是这个程序集的全部实体系统（标了 [Entity] 的）和实体类型，
/// 启动时自动登记到 Fantasy.Entitas.EntitySystemRegistry。
/// </summary>
[Generator]
public sealed class EntitySystemGenerator : IIncrementalGenerator
{
    // 管线里只传能按值比较的数据（元组、字符串、bool）：代码没变时生成步骤直接用缓存。
    // Item 是 (IsSystem, Type, EntityType)：IsSystem 为 false 时是实体类型，EntityType 为 null。

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assembly = context.CompilationProvider.Select(static (compilation, _) =>
        {
            var entity = compilation.GetTypeByMetadataName("Fantasy.Entitas.Entity");

            // 和 Fantasy-Next.Unity 的生成器规则一致：只处理定义了 FANTASY 的程序集。实体包自己的程序集不生成。
            var enabled = entity != null &&
                          !SymbolEqualityComparer.Default.Equals(entity.ContainingAssembly, compilation.Assembly) &&
                          compilation.SyntaxTrees.Any(static tree => tree.Options.PreprocessorSymbolNames.Contains("FANTASY"));

            // 程序集不引用 UnityEngine（asmdef 勾了 No Engine References）时不能写自动登记的特性，需要手动调用 Register()。
            var autoRegister = compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeOnLoadMethodAttribute") != null;

            return (Enabled: enabled, Name: compilation.AssemblyName ?? "Unknown", AutoRegister: autoRegister);
        });

        // 实体类型没有特性可以定位，所以统一看每个带基类列表的类：是实体系统还是实体类型。
        var items = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
                transform: static (ctx, _) => ctx.SemanticModel.GetDeclaredSymbol(ctx.Node) is INamedTypeSymbol symbol ? GetItem(symbol, ctx.Node) : null)
            .Where(static item => item != null)
            .Select(static (item, _) => item.Value)
            .Collect()
            .WithComparer(ArrayComparer.Instance);

        context.RegisterSourceOutput(assembly.Combine(items), static (spc, source) =>
        {
            var (info, all) = source;

            if (info.Enabled && all.Length > 0)
            {
                spc.AddSource("EntitySystemRegistrar.g.cs", Generate(info.Name, info.AutoRegister, all));
            }
        });
    }

    private static Item? GetItem(INamedTypeSymbol symbol, SyntaxNode node)
    {
        // 生成的代码要写 typeof(T) 和 new T()：T 必须能访问、不是抽象类或泛型，并且有公共无参构造函数。
        if (symbol.IsAbstract || symbol.IsGenericType || !IsAccessible(symbol) ||
            !symbol.InstanceConstructors.Any(static constructor => constructor.Parameters.Length == 0 && constructor.DeclaredAccessibility == Accessibility.Public))
        {
            return null;
        }

        // partial 类的每个带基类列表的声明都会走到这里（没写基类列表的声明进不来），只让其中第一个产生结果。
        // 不能拿所有声明里的第一个来比：它可能正好没写基类列表，那样就没有任何声明产生结果，实体不会被登记。
        var first = symbol.DeclaringSyntaxReferences.First(static reference => reference.GetSyntax() is ClassDeclarationSyntax { BaseList: not null });

        if (first.SyntaxTree != node.SyntaxTree || first.Span != node.Span)
        {
            return null;
        }

        var hasEntityAttribute = symbol.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == "Fantasy.Entitas.EntityAttribute");

        for (var baseType = symbol.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            switch (baseType.OriginalDefinition.ToDisplayString())
            {
                case "Fantasy.Entitas.Entity":
                {
                    return new Item(false, FullName(symbol), null);
                }
                case "Fantasy.Entitas.AwakeSystem<T>":
                case "Fantasy.Entitas.UpdateSystem<T>":
                case "Fantasy.Entitas.LateUpdateSystem<T>":
                case "Fantasy.Entitas.FixedUpdateSystem<T>":
                case "Fantasy.Entitas.DestroySystem<T>":
                {
                    // 没标 [Entity] 的系统不注册，和服务器的规则一样。
                    return hasEntityAttribute ? new Item(true, FullName(symbol), FullName(baseType.TypeArguments[0])) : null;
                }
            }
        }

        return null;
    }

    // 嵌套在 private 类型或泛型类里的类，生成的代码访问不到。
    private static bool IsAccessible(INamedTypeSymbol symbol)
    {
        for (var type = symbol; type != null; type = type.ContainingType)
        {
            if (type.IsGenericType || type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
            {
                return false;
            }
        }

        return true;
    }

    private static string FullName(ITypeSymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string Generate(string assemblyName, bool autoRegister, ImmutableArray<Item> items)
    {
        // 排序让输出和文件的遍历顺序无关。
        var systems = items.Where(static item => item.Item1).OrderBy(static item => item.Item2, StringComparer.Ordinal).ToArray();
        var entities = items.Where(static item => !item.Item1).OrderBy(static item => item.Item2, StringComparer.Ordinal).ToArray();
        var className = assemblyName.Replace("-", "_").Replace(".", "_") + "_EntitySystemRegistrar";
        var assemblyId = $"global::Fantasy.Helper.HashCodeHelper.ComputeHash64(\"{assemblyName}\")";

        var code = new StringBuilder();
        code.AppendLine("// <auto-generated>This code was generated by Fantasy.Entitas.SourceGenerator.</auto-generated>");
        code.AppendLine("#pragma warning disable CS1591");
        code.AppendLine();
        code.AppendLine("namespace Fantasy.Generated");
        code.AppendLine("{");
        code.AppendLine($"    /// <summary>Auto-generated entity system registration class for {assemblyName}</summary>");
        code.AppendLine($"    public sealed class {className} : global::Fantasy.Entitas.IEntitySystemRegistrar");
        code.AppendLine("    {");
        code.AppendLine($"        public long AssemblyId {{ get; }} = {assemblyId};");
        code.AppendLine();
        code.AppendLine("        private readonly global::System.RuntimeTypeHandle[] _entityTypeHandles = new global::System.RuntimeTypeHandle[]");
        code.AppendLine("        {");
        foreach (var system in systems)
        {
            code.AppendLine($"            typeof({system.Item3}).TypeHandle,");
        }
        code.AppendLine("        };");
        code.AppendLine();
        code.AppendLine("        private readonly global::Fantasy.Entitas.IEntitySystem[] _systems = new global::Fantasy.Entitas.IEntitySystem[]");
        code.AppendLine("        {");
        foreach (var system in systems)
        {
            code.AppendLine($"            new {system.Item2}(),");
        }
        code.AppendLine("        };");
        code.AppendLine();
        code.AppendLine("        private readonly global::Fantasy.Entitas.EntityFactory[] _factories = new global::Fantasy.Entitas.EntityFactory[]");
        code.AppendLine("        {");
        foreach (var entity in entities)
        {
            code.AppendLine($"            global::Fantasy.Entitas.EntityFactory.Of<{entity.Item2}>(),");
        }
        code.AppendLine("        };");
        code.AppendLine();
        code.AppendLine("        public global::System.RuntimeTypeHandle[] EntityTypeHandles() => _entityTypeHandles;");
        code.AppendLine("        public global::Fantasy.Entitas.IEntitySystem[] Systems() => _systems;");
        code.AppendLine("        public global::Fantasy.Entitas.EntityFactory[] Factories() => _factories;");
        code.AppendLine();
        code.AppendLine("        /// <summary>Registers this assembly's entity systems. Called automatically at startup; call it yourself for an assembly loaded later (e.g. HybridCLR).</summary>");
        if (autoRegister)
        {
            code.AppendLine("        [global::UnityEngine.RuntimeInitializeOnLoadMethod(global::UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]");
        }
        code.AppendLine($"        public static void Register() => global::Fantasy.Entitas.EntitySystemRegistry.Register(new {className}());");
        code.AppendLine();
        code.AppendLine("        /// <summary>Call it before unloading the assembly.</summary>");
        code.AppendLine($"        public static void Unregister() => global::Fantasy.Entitas.EntitySystemRegistry.Unregister({assemblyId});");
        code.AppendLine("    }");
        code.AppendLine("}");
        return code.ToString();
    }

    // ImmutableArray 默认按引用比较，每次都会被当成变了；这里按内容比较。
    private sealed class ArrayComparer : IEqualityComparer<ImmutableArray<Item>>
    {
        public static readonly ArrayComparer Instance = new();

        public bool Equals(ImmutableArray<Item> x, ImmutableArray<Item> y) => x.SequenceEqual(y);

        public int GetHashCode(ImmutableArray<Item> array) => array.Length;
    }
}
