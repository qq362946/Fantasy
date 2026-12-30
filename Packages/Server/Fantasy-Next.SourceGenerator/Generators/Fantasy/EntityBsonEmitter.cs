using System.Text;
using Fantasy.SourceGenerator.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fantasy.SourceGenerator.Generators;

// 为标了 [EntitySerialize(Database = true)] 的实体生成 Bson 读写代码（直接调用 IBsonWriter / IBsonReader，没有反射）。
// 保存的成员：公共的、可读可写的实例字段和属性（含基类的），标了 [BsonIgnore] 的除外，[BsonElement("x")] 可以改名。
// 实体用到的普通类和结构体里，属性只保存自动属性（{ get; set; }），手写 get / set 的属性不保存。
// 支持的类型：基础类型、string、decimal、DateTime、UInt128 / Int128、枚举、byte[]、T?、T[]、List<T>、HashSet<T>、
// Dictionary<K, V>（K 是 string、整数或枚举），以及由这些组成的普通类和结构体。其他类型报 FANTASY003。
// 基础类型直接内联读写；其余每个类型生成一对方法 W_{id} / R_{id}，id 由类型名算出来（见 Id），和别的实体无关：
// 所以每个实体可以单独生成、单独缓存，多个实体用到同一个类型时生成的方法完全相同，合并时去重即可。
// 每个实体用一个新的 EntityBsonEmitter。
internal sealed record BsonSharedMethod(string Id, string Code);

// 一个成员在库里的名字：Type 是声明这个成员的类型在运行时的完整名（Type.FullName 的写法）。
internal sealed record BsonMemberName(string Type, string Member, string Element);

internal sealed class EntityBsonEmitter
{
    private const string Helper = "global::Fantasy.Entitas.EntityBson";

    internal static readonly DiagnosticDescriptor Unsupported = new(
        "FANTASY003",
        "Member cannot be saved to the database",
        "'{0}.{1}' cannot be saved to the database: type '{2}' is not supported. Use a supported type or mark the member [BsonIgnore].",
        "Fantasy",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private sealed class Codec(Func<string, string> write, string read)
    {
        public readonly Func<string, string> Write = write;
        public readonly string Read = read;
    }

    private sealed class Member(string name, string access, Codec codec)
    {
        public readonly string Name = name;
        public readonly string Access = access;
        public readonly Codec Codec = codec;
    }

    private readonly IAssemblySymbol _assembly;
    // 每个需要单独方法的类型的 id；空字符串表示不支持。
    private readonly Dictionary<ITypeSymbol, string> _methods = new(SymbolEqualityComparer.Default);

    /// <summary>
    /// 这个实体用到的、需要单独方法的类型（集合、普通类和结构体）：id 和方法的代码。
    /// </summary>
    public readonly List<BsonSharedMethod> Shared = new();

    /// <summary>
    /// 这个实体和它用到的普通类、结构体的全部可保存成员：成员名 -> 库里的名字。按 Lambda 查询时用它把 d.Level 换成字段名。
    /// </summary>
    public readonly List<BsonMemberName> Names = new();

    // 和运行时 Type.FullName 一致的写法：嵌套类型用 + 连接，泛型类型用定义（List`1）。
    private static string ClrName(INamedTypeSymbol type)
    {
        type = type.OriginalDefinition;
        var name = type.MetadataName;

        for (var outer = type.ContainingType; outer != null; outer = outer.ContainingType)
        {
            name = outer.MetadataName + "+" + name;
        }

        return type.ContainingNamespace is { IsGlobalNamespace: false } @namespace ? @namespace.ToDisplayString() + "." + name : name;
    }
    // 最近一次失败时真正不支持的那个类型，用来写报错信息。
    private string _offender;

    public EntityBsonEmitter(Compilation compilation)
    {
        _assembly = compilation.Assembly;
    }

    /// <summary>
    /// 由类型名算出稳定的方法后缀：便于阅读的短名加完整名的哈希（短名可能重复，完整名不会）。
    /// </summary>
    public static string Id(ITypeSymbol type)
    {
        var hash = 2166136261u;

        foreach (var c in type.GetFullName())
        {
            hash = unchecked((hash ^ c) * 16777619u);
        }

        var name = new string(type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat).Select(static c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return $"{name}_{hash:x8}";
    }

    /// <summary>
    /// 生成一个实体类型的读写方法 W_{id} / R_{id}，返回代码。不支持的成员通过 report 报错并跳过。
    /// </summary>
    public string Entity(INamedTypeSymbol entity, string n, Action<ISymbol, string> report)
    {
        var members = Members(entity, report);
        var type = entity.GetFullName();
        var _code = new StringBuilder();

        _code.AppendLine($"        internal static void W_{n}(IBsonWriter writer, global::Fantasy.Entitas.Entity entity)");
        _code.AppendLine("        {");
        if (members.Count > 0)
        {
            _code.AppendLine($"            var value = ({type})entity;");
            foreach (var member in members)
            {
                _code.AppendLine($"            writer.WriteName({member.Name}); {member.Codec.Write("value." + member.Access)}");
            }
        }
        _code.AppendLine("        }");
        // 读：框架按成员名在前缀树里查到序号再调进来，这里按序号分支，不比较字符串。
        _code.AppendLine($"        internal static void R_{n}(IBsonReader reader, int index, global::Fantasy.Entitas.Entity entity)");
        _code.AppendLine("        {");
        if (members.Count > 0)
        {
            _code.AppendLine($"            var value = ({type})entity;");
            _code.AppendLine("            switch (index)");
            _code.AppendLine("            {");
            for (var i = 0; i < members.Count; i++)
            {
                _code.AppendLine($"                case {i}: value.{members[i].Access} = {members[i].Codec.Read}; break;");
            }
            _code.AppendLine("            }");
        }
        _code.AppendLine("        }");
        Decoder(_code, n, "EntityNames", members);
        return _code.ToString();
    }

    // 成员名的前缀树（名字 -> 序号）和每个线程一个的解码器。解码器读完名字后立刻被取走结果，所以嵌套读同一个类型时可以共用。
    private static void Decoder(StringBuilder code, string n, string factory, List<Member> members)
    {
        code.AppendLine($"        private static readonly BsonTrie<int> N_{n} = {Helper}.{factory}({string.Join(", ", members.Select(static member => member.Name))});");
        code.AppendLine($"        [global::System.ThreadStatic] private static TrieNameDecoder<int> _d_{n};");
        code.AppendLine($"        internal static TrieNameDecoder<int> D_{n}() => _d_{n} ??= new TrieNameDecoder<int>(N_{n});");
    }

    /// <summary>
    /// 把方法包进生成的类。类是 partial 的：每个实体一个文件，共用类型的方法另外一个文件。
    /// </summary>
    public static string Wrap(string className, string code)
    {
        var builder = new StringBuilder();
        builder.AppendLine(GeneratorConstants.AutoGeneratedHeader);
        builder.AppendLine("using MongoDB.Bson;");
        builder.AppendLine("using MongoDB.Bson.IO;");
        builder.AppendLine($"namespace {GeneratorConstants.GeneratedNamespace}");
        builder.AppendLine("{");
        builder.AppendLine($"    internal static partial class {className}");
        builder.AppendLine("    {");
        builder.Append(code);
        builder.AppendLine("    }");
        builder.AppendLine("}");
        return builder.ToString();
    }

    // report 为 null 时（普通类和结构体）：有一个成员不支持就整体不支持，返回 null。
    private List<Member> Members(INamedTypeSymbol type, Action<ISymbol, string> report)
    {
        var members = new List<Member>();
        var names = new HashSet<string>();

        // 从子类到基类：子类用 new 隐藏了基类成员时只保留子类的。
        for (var current = type; current != null && current.SpecialType == SpecialType.None && current.ToDisplayString() != "Fantasy.Entitas.Entity"; current = current.BaseType)
        {
            foreach (var symbol in current.GetMembers())
            {
                ITypeSymbol memberType;

                switch (symbol)
                {
                    case IFieldSymbol { IsStatic: false, IsConst: false, IsReadOnly: false, IsImplicitlyDeclared: false, DeclaredAccessibility: Accessibility.Public } field:
                        memberType = field.Type;
                        break;
                    case IPropertySymbol { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public, GetMethod.DeclaredAccessibility: Accessibility.Public, SetMethod: { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } } property:
                        // 普通类和结构体只保存自动属性：算出来的属性（float3.xyz 的类型还是 float3）会重复存数据，甚至无限递归。
                        if (report == null && !IsAuto(property))
                        {
                            continue;
                        }

                        memberType = property.Type;
                        break;
                    default:
                        continue;
                }

                var name = symbol.Name;
                var ignored = false;

                foreach (var attribute in symbol.GetAttributes())
                {
                    switch (attribute.AttributeClass?.ToDisplayString())
                    {
                        case "MongoDB.Bson.Serialization.Attributes.BsonIgnoreAttribute":
                            ignored = true;
                            break;
                        case "MongoDB.Bson.Serialization.Attributes.BsonElementAttribute" when attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string elementName:
                            name = elementName;
                            break;
                    }
                }

                if (ignored || !names.Add(name))
                {
                    continue;
                }

                _offender = null;
                var codec = Get(memberType);

                if (codec == null)
                {
                    if (report == null)
                    {
                        return null;
                    }

                    report(symbol, _offender ?? memberType.ToDisplayString());
                    continue;
                }

                members.Add(new Member(SymbolDisplay.FormatLiteral(name, true), symbol.Name, codec));
                Names.Add(new BsonMemberName(ClrName(symbol.ContainingType), symbol.Name, name));
            }
        }

        return members;
    }

    // 源码里的自动属性有关联的后备字段；引用的程序集里看不到私有字段，改看访问器上的 [CompilerGenerated]。
    private static bool IsAuto(IPropertySymbol property)
    {
        return property.ContainingType.GetMembers().Any(member => member is IFieldSymbol field && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property)) ||
               property.GetMethod!.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
    }

    private Codec Get(ITypeSymbol type)
    {
        var name = type.GetFullName();

        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
                return new Codec(v => $"writer.WriteBoolean({v});", "reader.ReadBoolean()");
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_Char:
                return new Codec(v => $"writer.WriteInt32({v});", $"({name}){Helper}.ReadInt64(reader)");
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
                return new Codec(v => $"writer.WriteInt64((long){v});", $"({name}){Helper}.ReadInt64(reader)");
            case SpecialType.System_Single:
            case SpecialType.System_Double:
                return new Codec(v => $"writer.WriteDouble({v});", $"({name}){Helper}.ReadDouble(reader)");
            case SpecialType.System_Decimal:
                return new Codec(v => $"writer.WriteDecimal128({v});", "global::MongoDB.Bson.Decimal128.ToDecimal(reader.ReadDecimal128())");
            case SpecialType.System_String:
                return new Codec(v => $"{Helper}.WriteString(writer, {v});", $"{Helper}.ReadString(reader)");
            case SpecialType.System_DateTime:
                return new Codec(v => $"{Helper}.WriteDateTime(writer, {v});", $"{Helper}.ReadDateTime(reader)");
        }

        switch (name)
        {
            case "global::System.UInt128":
                return new Codec(v => $"{Helper}.WriteUInt128(writer, {v});", $"{Helper}.ReadUInt128(reader)");
            case "global::System.Int128":
                return new Codec(v => $"{Helper}.WriteUInt128(writer, (global::System.UInt128){v});", $"(global::System.Int128){Helper}.ReadUInt128(reader)");
        }

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } && IsAccessible(type))
        {
            return IsWide(underlying)
                ? new Codec(v => $"writer.WriteInt64((long){v});", $"({name}){Helper}.ReadInt64(reader)")
                : new Codec(v => $"writer.WriteInt32((int){v});", $"({name}){Helper}.ReadInt64(reader)");
        }

        if (type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte })
        {
            return new Codec(v => $"{Helper}.WriteBytes(writer, {v});", $"{Helper}.ReadBytes(reader)");
        }

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            var inner = Get(nullable.TypeArguments[0]);
            return inner == null
                ? null
                : new Codec(v => $"if ({v}.HasValue) {{ {inner.Write(v + ".GetValueOrDefault()")} }} else {{ writer.WriteNull(); }}", $"({Helper}.IsNull(reader) ? default({name}) : ({name}){inner.Read})");
        }

        var n = Method(type, name);
        return n.Length == 0 ? null : new Codec(v => $"W_{n}(writer, {v});", $"R_{n}(reader)");
    }

    private static bool IsWide(INamedTypeSymbol type) => type.SpecialType is SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64;

    private string Method(ITypeSymbol type, string name)
    {
        if (_methods.TryGetValue(type, out var n))
        {
            if (n.Length == 0)
            {
                _offender ??= type.ToDisplayString();
            }

            return n;
        }

        // 先登记再生成：类型引用自己（class Node { Node Next; }）时直接用这个 id。
        n = _methods[type] = Id(type);
        var body = IsAccessible(type) ? Body(type, name, n) : null;

        if (body == null)
        {
            _offender ??= type.ToDisplayString();
            return _methods[type] = string.Empty;
        }

        Shared.Add(new BsonSharedMethod(n, body));
        return n;
    }

    private string Body(ITypeSymbol type, string name, string n)
    {
        if (type is IArrayTypeSymbol { Rank: 1 } array)
        {
            var list = $"global::System.Collections.Generic.List<{array.ElementType.GetFullName()}>";
            return Sequence(name, n, array.ElementType, $"new {list}()", "value.ToArray()");
        }

        if (type is not INamedTypeSymbol named)
        {
            return null;
        }

        switch (named.OriginalDefinition.ToDisplayString())
        {
            case "System.Collections.Generic.List<T>":
            case "System.Collections.Generic.HashSet<T>":
                return Sequence(name, n, named.TypeArguments[0], $"new {name}()", "value");
            case "System.Collections.Generic.Dictionary<TKey, TValue>":
                return Map(name, n, named.TypeArguments[0], named.TypeArguments[1]);
        }

        return Object(named, name, n);
    }

    private string Sequence(string name, string n, ITypeSymbol elementType, string create, string result)
    {
        var element = Get(elementType);

        if (element == null)
        {
            return null;
        }

        return $$"""
                    internal static void W_{{n}}(IBsonWriter writer, {{name}} value)
                    {
                        if (value == null) { writer.WriteNull(); return; }
                        writer.WriteStartArray();
                        foreach (var item in value) { {{element.Write("item")}} }
                        writer.WriteEndArray();
                    }
                    internal static {{name}} R_{{n}}(IBsonReader reader)
                    {
                        if ({{Helper}}.IsNull(reader)) { return null; }
                        var value = {{create}};
                        reader.ReadStartArray();
                        while (reader.ReadBsonType() != BsonType.EndOfDocument) { value.Add({{element.Read}}); }
                        reader.ReadEndArray();
                        return {{result}};
                    }

            """;
    }

    // Bson 文档的键只能是字符串：整数和枚举的键按十进制文本存。
    private string Map(string name, string n, ITypeSymbol keyType, ITypeSymbol valueType)
    {
        var value = Get(valueType);
        var keyName = keyType.GetFullName();
        const string culture = "global::System.Globalization.CultureInfo.InvariantCulture";
        string toText, parse;

        if (keyType.SpecialType == SpecialType.System_String)
        {
            toText = "pair.Key";
            parse = "reader.ReadName()";
        }
        else if (keyType is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } && IsAccessible(keyType))
        {
            var number = underlying.SpecialType == SpecialType.System_UInt64 ? "ulong" : "long";
            toText = $"(({number})pair.Key).ToString({culture})";
            parse = $"({keyName}){number}.Parse(reader.ReadName(), {culture})";
        }
        else if (keyType.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16
                 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
                 || keyName is "global::System.UInt128" or "global::System.Int128")
        {
            toText = $"pair.Key.ToString({culture})";
            parse = $"{keyName}.Parse(reader.ReadName(), {culture})";
        }
        else
        {
            _offender ??= $"{keyType.ToDisplayString()} as a dictionary key";
            return null;
        }

        if (value == null)
        {
            return null;
        }

        return $$"""
                    internal static void W_{{n}}(IBsonWriter writer, {{name}} value)
                    {
                        if (value == null) { writer.WriteNull(); return; }
                        writer.WriteStartDocument();
                        foreach (var pair in value) { writer.WriteName({{toText}}); {{value.Write("pair.Value")}} }
                        writer.WriteEndDocument();
                    }
                    internal static {{name}} R_{{n}}(IBsonReader reader)
                    {
                        if ({{Helper}}.IsNull(reader)) { return null; }
                        var value = new {{name}}();
                        reader.ReadStartDocument();
                        while (reader.ReadBsonType() != BsonType.EndOfDocument) { var key = {{parse}}; value[key] = {{value.Read}}; }
                        reader.ReadEndDocument();
                        return value;
                    }

            """;
    }

    // 普通的类或结构体：按成员写成一个内嵌文档。实体不能当字段保存（应该作为组件挂上去）。
    private string Object(INamedTypeSymbol type, string name, string n)
    {
        var isClass = type.TypeKind == TypeKind.Class;

        if (!isClass && type.TypeKind != TypeKind.Struct || type.IsAbstract || type.SpecialType != SpecialType.None)
        {
            return null;
        }

        if (isClass)
        {
            if (!type.InstanceConstructors.Any(static constructor => constructor.Parameters.Length == 0 && constructor.DeclaredAccessibility == Accessibility.Public))
            {
                return null;
            }

            for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                if (baseType.ToDisplayString() == "Fantasy.Entitas.Entity")
                {
                    return null;
                }
            }
        }

        // 一个可保存的成员都没有的类型（TimeSpan、Guid 这类）存出来是空文档，等于丢数据，按不支持处理。
        if (Members(type, null) is not { Count: > 0 } members)
        {
            return null;
        }

        var builder = new StringBuilder();
        builder.AppendLine($"        internal static void W_{n}(IBsonWriter writer, {name} value)");
        builder.AppendLine("        {");
        if (isClass)
        {
            builder.AppendLine("            if (value == null) { writer.WriteNull(); return; }");
        }
        builder.AppendLine("            writer.WriteStartDocument();");
        foreach (var member in members)
        {
            builder.AppendLine($"            writer.WriteName({member.Name}); {member.Codec.Write("value." + member.Access)}");
        }
        builder.AppendLine("            writer.WriteEndDocument();");
        builder.AppendLine("        }");
        builder.AppendLine($"        internal static {name} R_{n}(IBsonReader reader)");
        builder.AppendLine("        {");
        if (isClass)
        {
            builder.AppendLine($"            if ({Helper}.IsNull(reader)) {{ return null; }}");
        }
        builder.AppendLine($"            var value = new {name}();");
        builder.AppendLine("            reader.ReadStartDocument();");
        builder.AppendLine($"            var decoder = D_{n}();");
        builder.AppendLine("            while (reader.ReadBsonType() != BsonType.EndOfDocument)");
        builder.AppendLine("            {");
        builder.AppendLine("                reader.ReadName(decoder);");
        builder.AppendLine("                switch (decoder.Found ? decoder.Value : -1)");
        builder.AppendLine("                {");
        for (var i = 0; i < members.Count; i++)
        {
            builder.AppendLine($"                    case {i}: value.{members[i].Access} = {members[i].Codec.Read}; break;");
        }
        builder.AppendLine("                    default: reader.SkipValue(); break;");
        builder.AppendLine("                }");
        builder.AppendLine("            }");
        builder.AppendLine("            reader.ReadEndDocument();");
        builder.AppendLine("            return value;");
        builder.AppendLine("        }");
        Decoder(builder, n, "Names", members);
        builder.AppendLine();
        return builder.ToString();
    }

    // 生成的代码在业务程序集里：类型（连同外层类型和泛型参数）必须是公共的，或者是本程序集的 internal。
    private bool IsAccessible(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            return IsAccessible(array.ElementType);
        }

        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        for (var current = named; current != null; current = current.ContainingType)
        {
            var visible = current.DeclaredAccessibility == Accessibility.Public ||
                          current.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal &&
                          SymbolEqualityComparer.Default.Equals(current.ContainingAssembly, _assembly);

            if (!visible)
            {
                return false;
            }
        }

        return named.TypeArguments.All(IsAccessible);
    }
}
