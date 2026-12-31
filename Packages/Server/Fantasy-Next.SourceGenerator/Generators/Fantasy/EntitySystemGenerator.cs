using System.Collections.Immutable;
using Fantasy.SourceGenerator.Common;
using MemoryPack.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fantasy.SourceGenerator.Generators;

internal sealed class EntitySystemGenerator
{
    private const string EntityAttributeFullName = "Fantasy.Entitas.EntityAttribute";

    private record EntitySystemInfo(string Scene, string TypeFullName, string EntityTypeFullName);

    // 一个实体类型的全部信息，在分析阶段就算好，全是可以按值比较的数据（字符串、bool），这样实体没变时后面的步骤直接用缓存。
    // HasAttribute：标了 [EntitySerialize]。IsSerializable / IsTransferable / IsPersistable：其中 MemoryPack / Transfer / Database 为 true。
    // CanPack：同时标了 [MemoryPackable] 并声明为 partial。Bson：生成好的 Bson 读写代码，不需要时为 null。
    private sealed record EntityTypeInfo(string TypeFullName, bool HasAttribute, bool IsSerializable, bool IsTransferable, bool IsPersistable, bool CanPack, LocationInfo Location, BsonInfo Bson, string SeparateRoot, string SeparateTable, string SeparateError);

    private sealed record BsonInfo(string Id, string Code, EquatableArray<BsonSharedMethod> Shared, EquatableArray<BsonError> Errors, EquatableArray<BsonMemberName> Names);

    private sealed record BsonError(string Member, string Type, LocationInfo Location);

    // 注册器只需要这几项：实体在文件里的位置变了（比如上面加了一行）时这几项不变，注册器就不用重新生成。
    private sealed record EntityRegistration(string TypeFullName, bool IsSerializable, bool IsTransferable, bool IsPersistable, string BsonId, string SeparateRoot, string SeparateTable);

    private static readonly DiagnosticDescriptor NeedsMemoryPack = new(
        "FANTASY001",
        "Serializable entity must be [MemoryPackable] and partial",
        "'{0}' is marked [EntitySerialize({1} = true)] but is not [MemoryPackable] or not declared partial: add [MemoryPackable] and the partial modifier",
        "Fantasy",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NeedsPurpose = new(
        "FANTASY002",
        "[EntitySerialize] must enable at least one purpose",
        "'{0}' is marked [EntitySerialize] without any purpose: set MemoryPack = true, Transfer = true and/or Database = true, or remove the attribute",
        "Fantasy",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidSeparateTable = new(
        "FANTASY004",
        "[SeparateTable] needs a database entity that is not a multi component",
        "'{0}' is marked [SeparateTable] but {1}",
        "Fantasy",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public EntitySystemGenerator(IncrementalGeneratorInitializationContext context)
    {
        var assembly = AssemblyInfo.Provider(context);

        var systemInfos = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                EntityAttributeFullName,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: (ctx, _) => GetSystemInfo(ctx))
            .Where(static info => info != null);

        // 实体类型没有特性可以定位，只能看每个带基类列表的类是不是继承自 Entity。
        var entityTypes = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
                transform: static (ctx, _) => ctx.SemanticModel.GetDeclaredSymbol(ctx.Node) is INamedTypeSymbol symbol ? GetEntityType(symbol, ctx.Node, ctx.SemanticModel.Compilation, false) : null)
            .Where(static info => info != null);

        // 每个实体单独一步：报错。只有这个实体变了才重跑。
        context.RegisterSourceOutput(entityTypes.Combine(assembly), static (spc, source) =>
        {
            var (entityType, assemblyInfo) = source;

            if (!assemblyInfo.Enabled || !assemblyInfo.HasEntitySystem)
            {
                return;
            }

            var name = entityType.TypeFullName.Replace("global::", string.Empty);
            var location = entityType.Location?.ToLocation() ?? Location.None;

            if (entityType.HasAttribute && !entityType.IsSerializable && !entityType.IsTransferable && !entityType.IsPersistable)
            {
                spc.ReportDiagnostic(Diagnostic.Create(NeedsPurpose, location, name));
            }
            else if ((entityType.IsSerializable || entityType.IsTransferable) && !entityType.CanPack)
            {
                spc.ReportDiagnostic(Diagnostic.Create(NeedsMemoryPack, location, name, entityType.IsSerializable ? "MemoryPack" : "Transfer"));
            }

            if (entityType.SeparateError != null)
            {
                spc.ReportDiagnostic(Diagnostic.Create(InvalidSeparateTable, location, name, entityType.SeparateError));
            }
        });

        // 注册器：依赖全部系统和全部实体的注册信息，其中任何一项变了才重新生成。
        var registrations = entityTypes
            .Select(static (info, _) => new EntityRegistration(info.TypeFullName, info.IsSerializable && info.CanPack, info.IsTransferable && info.CanPack, info.IsPersistable, info.Bson?.Id, info.SeparateError != null ? null : info.SeparateRoot, info.SeparateError != null ? null : info.SeparateTable))
            .CollectByValue();

        context.RegisterSourceOutput(assembly.Combine(systemInfos.CollectByValue()).Combine(registrations), static (spc, source) =>
        {
            var assemblyInfo = source.Left.Left;

            // 引用的框架里没有实体系统时不生成，和 AssemblyInitializerGenerator 里的判断保持一致。
            if (assemblyInfo.Enabled && assemblyInfo.HasEntitySystem)
            {
                GenerateCode(spc, assemblyInfo, source.Left.Right, source.Right);
            }
        });
    }

    /// <summary>
    /// Bson 读写代码的管线，由单独的生成器 <see cref="Fantasy.EntityBsonGenerator"/> 调用：
    /// IDE 按生成器分组显示生成的文件，这样 Bson 的文件有自己的一组，不和各个注册器混在一起。
    /// 注册器（上面的管线）按同样的规则算出方法名来引用这里生成的方法，两边必须用同一个 <see cref="GetEntityType"/>。
    /// </summary>
    internal static void RegisterBson(IncrementalGeneratorInitializationContext context)
    {
        var assembly = AssemblyInfo.Provider(context);

        // 只有标了 [EntitySerialize] 的类才会被分析。
        var entityTypes = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "Fantasy.Entitas.EntitySerializeAttribute",
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) => GetEntityType((INamedTypeSymbol)ctx.TargetSymbol, ctx.TargetNode, ctx.SemanticModel.Compilation, true))
            .Where(static info => info?.Bson != null);

        // 每个实体单独一步：它自己的 Bson 读写代码（一个实体一个文件）和成员类型的报错。只有这个实体变了才重跑。
        context.RegisterSourceOutput(entityTypes.Combine(assembly), static (spc, source) =>
        {
            var (entityType, assemblyInfo) = source;

            if (!assemblyInfo.Enabled || !assemblyInfo.HasEntitySystem)
            {
                return;
            }

            var name = entityType.TypeFullName.Replace("global::", string.Empty);

            foreach (var error in entityType.Bson.Errors)
            {
                // 成员在基类、基类又不在源码里时定位不到，退回到实体类型的位置。
                spc.ReportDiagnostic(Diagnostic.Create(EntityBsonEmitter.Unsupported, (error.Location ?? entityType.Location)?.ToLocation() ?? Location.None, name, error.Member, error.Type));
            }

            var className = assemblyInfo.GetAssemblyName("EntityBson", out _, out _);
            spc.AddSource($"{entityType.Bson.Id}.g.cs", EntityBsonEmitter.Wrap(className, entityType.Bson.Code));
        });

        // 多个实体共用的类型（List<int>、普通类等）的读写方法：合并去重后放在一个文件里。
        var sharedMethods = entityTypes
            .SelectMany(static (info, _) => info.Bson.Shared)
            .CollectByValue();

        context.RegisterSourceOutput(sharedMethods.Combine(assembly), static (spc, source) =>
        {
            var (methods, assemblyInfo) = source;

            if (!assemblyInfo.Enabled || !assemblyInfo.HasEntitySystem || methods.Length == 0)
            {
                return;
            }

            var code = new System.Text.StringBuilder();

            // 同一个类型在不同实体里生成的方法完全相同，按 id 去重；排序让输出和实体的顺序无关。
            foreach (var method in methods.GroupBy(static method => method.Id).Select(static group => group.First()).OrderBy(static method => method.Id, StringComparer.Ordinal))
            {
                code.Append(method.Code);
            }

            var className = assemblyInfo.GetAssemblyName("EntityBson", out _, out _);
            spc.AddSource("_Shared.g.cs", EntityBsonEmitter.Wrap(className, code.ToString()));
        });

        // 成员名对照表：程序集加载时登记一次（ModuleInitializer），按 Lambda 查询时用。
        var memberNames = entityTypes
            .SelectMany(static (info, _) => info.Bson.Names)
            .CollectByValue();

        context.RegisterSourceOutput(memberNames.Combine(assembly), static (spc, source) =>
        {
            var (names, assemblyInfo) = source;

            if (!assemblyInfo.Enabled || !assemblyInfo.HasEntitySystem || names.Length == 0)
            {
                return;
            }

            var code = new System.Text.StringBuilder();
            code.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
            code.AppendLine("        internal static void RegisterNames()");
            code.AppendLine("        {");

            // 多个实体用到同一个类型时成员会重复出现，去重；排序让输出和实体的顺序无关。
            foreach (var name in names.Distinct().OrderBy(static name => name.Type, StringComparer.Ordinal).ThenBy(static name => name.Member, StringComparer.Ordinal))
            {
                code.AppendLine($"            global::Fantasy.Entitas.EntityBson.Name({Literal(name.Type)}, {Literal(name.Member)}, {Literal(name.Element)});");
            }

            code.AppendLine("        }");
            var className = assemblyInfo.GetAssemblyName("EntityBson", out _, out _);
            spc.AddSource("_Names.g.cs", EntityBsonEmitter.Wrap(className, code.ToString()));

            static string Literal(string text) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(text, true);
        });
    }

    private static EntitySystemInfo GetSystemInfo(GeneratorAttributeSyntaxContext context)
    {
        var symbol = (INamedTypeSymbol)context.TargetSymbol;

        if (symbol.IsAbstract)
        {
            return null;
        }

        var attribute = context.Attributes[0];

        var scene = attribute.ConstructorArguments.Length > 0
            ? attribute.ConstructorArguments[0].Value as string
            : null;

        var currentType = symbol.BaseType;

        while (currentType != null)
        {
            if (currentType.IsGenericType)
            {
                switch (currentType.OriginalDefinition.ToDisplayString())
                {
                    case "Fantasy.Entitas.AwakeSystem<T>":
                    case "Fantasy.Entitas.UpdateSystem<T>":
                    case "Fantasy.Entitas.DestroySystem<T>":
                    case "Fantasy.Entitas.DeserializeSystem<T>":
                    case "Fantasy.Entitas.TransferOutSystem<T>":
                    case "Fantasy.Entitas.TransferInSystem<T>":
                    {
                        return new EntitySystemInfo(scene, symbol.GetFullName(), currentType.TypeArguments[0].GetFullName());
                    }
                }
            }

            currentType = currentType.BaseType;
        }

        return null;
    }

    // emitBson：是否生成 Bson 读写代码（Bson 生成器用）。为 false 时只算出方法名，给注册器引用。
    private static EntityTypeInfo GetEntityType(INamedTypeSymbol symbol, SyntaxNode node, Compilation compilation, bool emitBson)
    {
        // 生成的代码要写 EntityFactory.Of<T>()：T 必须能访问、不是抽象类或泛型定义，并且有公共无参构造函数。
        if (symbol.IsAbstract || symbol.IsGenericType || !CollectibleGenerator.IsAccessible(symbol) ||
            !symbol.InstanceConstructors.Any(static constructor => constructor.Parameters.Length == 0 && constructor.DeclaredAccessibility == Accessibility.Public))
        {
            return null;
        }

        // partial 类的每个带基类列表的声明都会走到这里（没写基类列表的声明进不来），只让其中第一个产生结果，其余的跳过。
        // 不能拿所有声明里的第一个来比：它可能正好没写基类列表，那样就没有任何声明产生结果，实体不会被登记。
        // Bson 生成器是按特性找过来的，只会走到标了特性的那一个声明，不需要这一步。
        if (!emitBson)
        {
            var first = symbol.DeclaringSyntaxReferences.First(static reference => reference.GetSyntax() is ClassDeclarationSyntax { BaseList: not null });

            if (first.SyntaxTree != node.SyntaxTree || first.Span != node.Span)
            {
                return null;
            }
        }

        for (var baseType = symbol.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (baseType.ToDisplayString() == "Fantasy.Entitas.Entity")
            {
                var hasAttribute = false;
                var isSerializable = false;
                var isTransferable = false;
                var isPersistable = false;
                var isMemoryPackable = false;
                string separateRoot = null;
                string separateTable = null;
                var hasSeparateTable = false;
                var rootIsSeparate = false;

                foreach (var attribute in symbol.GetAttributes())
                {
                    switch (attribute.AttributeClass?.ToDisplayString())
                    {
                        case "Fantasy.Entitas.EntitySerializeAttribute":
                        {
                            hasAttribute = true;
                            isSerializable = attribute.NamedArguments.Any(static argument => argument.Key == "MemoryPack" && argument.Value.Value is true);
                            isTransferable = attribute.NamedArguments.Any(static argument => argument.Key == "Transfer" && argument.Value.Value is true);
                            isPersistable = attribute.NamedArguments.Any(static argument => argument.Key == "Database" && argument.Value.Value is true);
                            break;
                        }
                        case "Fantasy.Entitas.SeparateTableAttribute" when attribute.ConstructorArguments.Length == 2:
                        {
                            hasSeparateTable = true;
                            var root = attribute.ConstructorArguments[0].Value as ITypeSymbol;
                            separateRoot = root?.GetFullName();
                            rootIsSeparate = root != null && root.GetAttributes().Any(static rootAttribute => rootAttribute.AttributeClass?.ToDisplayString() == "Fantasy.Entitas.SeparateTableAttribute");
                            separateTable = attribute.ConstructorArguments[1].Value as string;
                            break;
                        }
                        case "MemoryPack.MemoryPackableAttribute":
                        {
                            isMemoryPackable = true;
                            break;
                        }
                    }
                }

                // 只要有一个声明写了 partial，所有声明就都是 partial。
                var isPartial = symbol.DeclaringSyntaxReferences.Any(static reference => reference.GetSyntax() is ClassDeclarationSyntax declaration && declaration.Modifiers.Any(static modifier => modifier.Text == "partial"));
                BsonInfo bson = null;

                // 引用了 MongoDB.Bson 时，标了 Database 的实体有 Bson 读写代码。
                if (isPersistable && compilation.GetTypeByMetadataName("MongoDB.Bson.IO.IBsonWriter") != null && compilation.GetTypeByMetadataName("Fantasy.Entitas.EntityBson") != null)
                {
                    var id = EntityBsonEmitter.Id(symbol);
                    var none = new EquatableArray<BsonSharedMethod>(Array.Empty<BsonSharedMethod>());

                    if (emitBson)
                    {
                        var emitter = new EntityBsonEmitter(compilation);
                        var errors = new List<BsonError>();
                        var code = emitter.Entity(symbol, id, (member, type) =>
                            errors.Add(new BsonError(member.Name, type, LocationInfo.From(member.Locations.FirstOrDefault(static location => location.IsInSource)))));
                        bson = new BsonInfo(id, code, new EquatableArray<BsonSharedMethod>(emitter.Shared.ToArray()), new EquatableArray<BsonError>(errors.ToArray()), new EquatableArray<BsonMemberName>(emitter.Names.ToArray()));
                    }
                    else
                    {
                        bson = new BsonInfo(id, null, none, new EquatableArray<BsonError>(Array.Empty<BsonError>()), new EquatableArray<BsonMemberName>(Array.Empty<BsonMemberName>()));
                    }
                }

                // [SeparateTable] 用错的原因；用对了是 null。
                var separateError = !hasSeparateTable
                    ? null
                    : !isPersistable
                        ? "is not marked [EntitySerialize(Database = true)]: add it, a separate table is only used when saving to the database"
                        : separateRoot == null || string.IsNullOrWhiteSpace(separateTable)
                            ? "has no collection name"
                            : symbol.AllInterfaces.Any(static type => type.ToDisplayString() == "Fantasy.Entitas.IMultiComponent")
                                ? "implements IMultiComponent: a separate table component shares its parent's Id, so there can only be one per parent"
                                : rootIsSeparate
                                    ? "its root type is itself a [SeparateTable] component: separate tables cannot be nested, declare it for the entity that owns both"
                                    : null;

                return new EntityTypeInfo(symbol.GetFullName(), hasAttribute, isSerializable, isTransferable, isPersistable, isMemoryPackable && isPartial, LocationInfo.From(symbol.Locations[0]), bson, separateRoot, separateTable, separateError);
            }
        }

        return null;
    }

    private static void GenerateCode(SourceProductionContext context, AssemblyInfo compilation, ImmutableArray<EntitySystemInfo> systemInfos, ImmutableArray<EntityRegistration> entityTypes)
    {
        var markerClassName = compilation.GetAssemblyName("EntitySystemRegistrar", out var assemblyName, out _);
        var bsonClassName = compilation.GetAssemblyName("EntityBson", out _, out _);
        var builder = new SourceCodeBuilder();
        // 添加文件头
        builder.AppendLine(GeneratorConstants.AutoGeneratedHeader);
        // 添加 using
        builder.AddUsings("System");
        // 开始命名空间
        builder.BeginDefaultNamespace();
        // 开始类定义（实现 IEntitySystemRegistrar 接口）
        builder.AddXmlComment($"Auto-generated entity system registration class for {assemblyName}");
        builder.BeginClass(markerClassName, "internal sealed", "global::Fantasy.Assembly.IEntitySystemRegistrar");
        builder.AppendLine("public string SourceGeneratorName { get; } = \"EntitySystemRegistrar\";");
        builder.AppendLine();
        builder.AppendLine("private readonly global::System.RuntimeTypeHandle[] _entityTypeHandles;");
        builder.AppendLine("private readonly global::Fantasy.Entitas.IEntitySystem[] _systems;");
        builder.AppendLine($"private readonly global::System.RuntimeTypeHandle[] _factoryTypeHandles = new global::System.RuntimeTypeHandle[{entityTypes.Length}];");
        builder.AppendLine($"private readonly global::Fantasy.Entitas.EntityFactory[] _factories = new global::Fantasy.Entitas.EntityFactory[{entityTypes.Length}];");
        var sceneGroups = new SceneGroups();
        builder.BeginMethod($"public {markerClassName}()");
        if (systemInfos.Length == 0)
        {
            builder.AppendLine("_entityTypeHandles = Array.Empty<global::System.RuntimeTypeHandle>();");
            builder.AppendLine("_systems = Array.Empty<global::Fantasy.Entitas.IEntitySystem>();");
        }
        else
        {
            builder.AppendLine($"_entityTypeHandles = new global::System.RuntimeTypeHandle[{systemInfos.Length}];");
            builder.AppendLine($"_systems = new global::Fantasy.Entitas.IEntitySystem[{systemInfos.Length}];");
            for (var i = 0; i < systemInfos.Length; i++)
            {
                var info = systemInfos[i];
                sceneGroups.Add(info.Scene, i);
                builder.AppendLine($"_systems[{i}] = new {info.TypeFullName}();");
                builder.AppendLine($"_entityTypeHandles[{i}] = typeof({info.EntityTypeFullName}).TypeHandle;");
            }
        }
        for (var i = 0; i < entityTypes.Length; i++)
        {
            var entityType = entityTypes[i];
            builder.AppendLine($"_factoryTypeHandles[{i}] = typeof({entityType.TypeFullName}).TypeHandle;");
            // 支持哪些用途在编译期就确定了，直接写进工厂；缺 [MemoryPackable] 的（报了 FANTASY001）按都不支持处理。
            builder.AppendLine($"_factories[{i}] = global::Fantasy.Entitas.EntityFactory.Of<{entityType.TypeFullName}>({(entityType.IsSerializable ? "true" : "false")}, {(entityType.IsTransferable ? "true" : "false")}, {(entityType.IsPersistable ? "true" : "false")}{(entityType.BsonId != null ? $", {bsonClassName}.W_{entityType.BsonId}, {bsonClassName}.R_{entityType.BsonId}, {bsonClassName}.D_{entityType.BsonId}" : string.Empty)}){(entityType.SeparateTable != null ? $".InSeparateTable(typeof({entityType.SeparateRoot}), {Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(entityType.SeparateTable, true)})" : string.Empty)};");
        }
        sceneGroups.WriteInitialization(builder);
        builder.EndMethod();
        builder.AppendLine();
        // 没有标注 Scene 的系统对所有 Scene 生效：某个 Scene 没有专属系统时回退到公共系统，而不是空。
        sceneGroups.WriteProtocolMembers(builder);
        builder.AppendLine();
        builder.AppendLine("public global::System.RuntimeTypeHandle[] EntityTypeHandles() => _entityTypeHandles;");
        builder.AppendLine("public global::Fantasy.Entitas.IEntitySystem[] Systems() => _systems;");
        builder.AppendLine("public global::System.RuntimeTypeHandle[] FactoryTypeHandles() => _factoryTypeHandles;");
        builder.AppendLine("public global::Fantasy.Entitas.EntityFactory[] Factories() => _factories;");
        builder.EndClass();
        builder.EndNamespace();
        context.AddSource($"{markerClassName}.g.cs", builder.ToString());
    }
}
