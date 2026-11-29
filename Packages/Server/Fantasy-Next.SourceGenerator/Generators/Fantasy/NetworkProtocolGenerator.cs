using System.Collections.Immutable;
using Fantasy.SourceGenerator.Common;
using LightProto.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.

namespace Fantasy.SourceGenerator.Generators;

internal sealed class NetworkProtocolGenerator 
{
    
    private const string NetworkProtocolAttributeFullName = "Fantasy.Network.NetworkProtocolAttribute";

    private sealed record NetworkProtocolInfo(
        string Scene,
        uint? OpCode,
        string? ResponseType,
        string? ResponseFactory,
        string FullName,
        int? RoamingType,
        bool HasProtoContract);
    
    public NetworkProtocolGenerator(IncrementalGeneratorInitializationContext context)
    {
        var networkProtocols = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                NetworkProtocolAttributeFullName,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: (ctx, _) => GetNetworkProtocolInfo(ctx))
            .CollectByValue();
        
        var compilationAndTypes = AssemblyInfo.Provider(context).Combine(networkProtocols);
        
        context.RegisterSourceOutput(compilationAndTypes, static (spc, source) =>
        {
            if (!source.Left.Enabled)
            {
                return;
            }
            
            GenerateCode(spc, source.Left, source.Right!);
        });
    }

    private static NetworkProtocolInfo GetNetworkProtocolInfo(GeneratorAttributeSyntaxContext context)
    {
        var symbol = (INamedTypeSymbol)context.TargetSymbol;
        var attribute = context.Attributes[0];

        var scene = attribute.ConstructorArguments.Length > 0
            ? attribute.ConstructorArguments[0].Value as string
            : null;

        // 获取 OpCode 方法的值
        var opCodeMethod = symbol.GetMembers("OpCode").OfType<IMethodSymbol>().FirstOrDefault();
        var opCodeValue = TryGetUIntMethodReturnValue(context.SemanticModel.Compilation, opCodeMethod);

        var responseType = symbol.GetMembers("ResponseType").OfType<IPropertySymbol>().FirstOrDefault()?.Type;
        var responseTypeName = responseType?.GetFullName();
        string? responseFactory = null;
        if (responseType != null)
        {
            var createCall = $"{responseTypeName}.Create()";
            var method = context.SemanticModel.GetSpeculativeSymbolInfo(context.TargetNode.SpanStart,
                SyntaxFactory.ParseExpression(createCall), SpeculativeBindingOption.BindAsExpression).Symbol;
            responseFactory = method is IMethodSymbol { IsStatic: true } factory &&
                SymbolEqualityComparer.Default.Equals(factory.ReturnType, responseType) &&
                context.SemanticModel.Compilation.IsSymbolAccessibleWithin(factory, context.SemanticModel.Compilation.Assembly)
                ? createCall
                : $"new {responseTypeName}()";
        }
        
        // 获取 RoamingType 属性的常量值（如 Fantasy.RoamingType.MapRoamingType => 10001），非漫游协议为 null
        // 只识别导出工具生成的表达式体写法 `RoamingType => 常量;`，手写 get { return ...; } 时需扩展
        int? roamingType = null;
        var roamingTypeSyntax = symbol.GetMembers("RoamingType").OfType<IPropertySymbol>().FirstOrDefault()
            ?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as PropertyDeclarationSyntax;
        if (roamingTypeSyntax?.ExpressionBody?.Expression is { } roamingTypeExpression &&
            context.SemanticModel.Compilation.GetSemanticModel(roamingTypeExpression.SyntaxTree)
                .GetConstantValue(roamingTypeExpression).Value is int roamingTypeValue)
        {
            roamingType = roamingTypeValue;
        }

        var hasProtoContract = symbol.GetAttributes().Any(attr =>
            attr.AttributeClass?.ToDisplayString() ==
            LightProtoGenerator.ProtoContractAttributeFullName);

        return new NetworkProtocolInfo(
            scene,
            opCodeValue ?? 0,
            responseTypeName,
            responseFactory,
            symbol.GetFullName(),
            roamingType,
            hasProtoContract);
    }

    private static void GenerateCode(SourceProductionContext context, AssemblyInfo compilation, ImmutableArray<NetworkProtocolInfo> networkProtocolInfos)
    {
        // 生成OpCode注册方法。
        GenerateOpCodeRegistrarCode(context, compilation, networkProtocolInfos);
        // 生成Request消息的ResponseType辅助方法。
        GenerateResponseTypeRegistrarCode(context, compilation, networkProtocolInfos);
        // 生成 ProtoBuf 泛型分发器（解决 IL2CPP 反射问题）
        GenerateProtoBufDelegates(context, compilation, networkProtocolInfos);
    }
    
    #region GenerateOpCodeRegistrarCode

    private static void GenerateOpCodeRegistrarCode(SourceProductionContext context, AssemblyInfo compilation, ImmutableArray<NetworkProtocolInfo> networkProtocolInfos)
    {
        var markerClassName = compilation.GetAssemblyName("OpCodeRegistrar", out var assemblyName, out _);
        var builder = new SourceCodeBuilder();
        // 添加文件头
        builder.AppendLine(GeneratorConstants.AutoGeneratedHeader);
        // 添加 using
        builder.AddUsings(
            "System",
            "System.Collections.Generic",
            "Fantasy.Assembly",
            "System.Runtime.CompilerServices"
        );
        builder.AppendLine();
        // 开始命名空间
        builder.BeginDefaultNamespace();
        // 开始类定义（实现 IOpCodeRegistrar 接口）
        builder.AddXmlComment($"Auto-generated OpCodeRegistrar class for {assemblyName}");
        builder.BeginClass(markerClassName, "internal sealed", "global::Fantasy.Assembly.IOpCodeRegistrar");
        builder.AppendLine("public string SourceGeneratorName { get; } = \"OpCodeRegistrar\";");
        builder.AppendLine();
        builder.AppendLine("private readonly uint[] _typeOpCodes;");
        builder.AppendLine("private readonly global::System.Type[] _opCodeTypes;");
        builder.AppendLine("private readonly global::System.Func<global::Fantasy.Stream.NetworkPackStream, global::Fantasy.Network.IPeerResponse>[] _peerResponseDeserializes;");
        builder.AppendLine("private readonly uint[] _roamingTypeOpCodes;");
        builder.AppendLine("private readonly int[] _roamingTypes;");
        builder.AppendLine();
        var sceneGroups = new SceneGroups();
        builder.BeginMethod($"public {markerClassName}()");
        if (networkProtocolInfos.IsEmpty)
        {
            builder.AppendLine("_typeOpCodes = Array.Empty<uint>();");
            builder.AppendLine("_opCodeTypes = Array.Empty<global::System.Type>();");
            builder.AppendLine("_peerResponseDeserializes = Array.Empty<global::System.Func<global::Fantasy.Stream.NetworkPackStream, global::Fantasy.Network.IPeerResponse>>();");
        }
        else
        {
            builder.AppendLine($"_typeOpCodes = new uint[{networkProtocolInfos.Length}];");
            builder.AppendLine($"_opCodeTypes = new global::System.Type[{networkProtocolInfos.Length}];");
            builder.AppendLine($"_peerResponseDeserializes = new global::System.Func<global::Fantasy.Stream.NetworkPackStream, global::Fantasy.Network.IPeerResponse>[{networkProtocolInfos.Length}];");
            for (var i = 0; i < networkProtocolInfos.Length; i++)
            {
                var info = networkProtocolInfos[i];
                sceneGroups.Add(info.Scene, i);
                builder.AppendLine($"_typeOpCodes[{i}] = {info.OpCode};");
                builder.AppendLine($"_opCodeTypes[{i}] = typeof({info.FullName});");
                // 内网响应没有处理器，收到后要按协议号直接反序列化：把泛型反序列化生成成委托，不必先查类型。
                // 协议号最高位为 1 是内网协议，其后 8 位是协议类型：3 = PeerResponse，6 = PeerRoamingResponse。
                var opCode = info.OpCode ?? 0;
                var protocol = (opCode >> 23) & 0xFF;
                if (opCode >> 31 == 1 && (protocol == 3 || protocol == 6))
                {
                    builder.AppendLine($"_peerResponseDeserializes[{i}] = (packStream) => global::Fantasy.Serialize.MemoryPackSerialize.Deserialize<{info.FullName}>(packStream);");
                }
            }
        }
        // 两个数组下标一一对应：第 i 个漫游协议的 OpCode 与它的 RoamingType。漫游表不按 Scene 划分：路由的 Gate 和发起方同样需要它
        var roamingInfos = networkProtocolInfos.Where(static info => info.RoamingType != null).ToArray();
        builder.AppendLine($"_roamingTypeOpCodes = new uint[] {{ {string.Join(", ", roamingInfos.Select(static info => info.OpCode))} }};");
        builder.AppendLine($"_roamingTypes = new int[] {{ {string.Join(", ", roamingInfos.Select(static info => info.RoamingType))} }};");
        sceneGroups.WriteInitialization(builder);
        builder.EndMethod();
        builder.AppendLine();
        sceneGroups.WriteProtocolMembers(builder);
        builder.AppendLine();
        builder.AddXmlComment("TypeOpCodes");
        builder.AppendLine("public uint[] TypeOpCodes() => _typeOpCodes;");
        builder.AppendLine();
        builder.AddXmlComment("OpCodeTypes");
        builder.AppendLine("public global::System.Type[] OpCodeTypes() => _opCodeTypes;");
        builder.AppendLine();
        builder.AddXmlComment("PeerResponseDeserializes");
        builder.AppendLine("public global::System.Func<global::Fantasy.Stream.NetworkPackStream, global::Fantasy.Network.IPeerResponse>[] PeerResponseDeserializes() => _peerResponseDeserializes;");
        builder.AppendLine();
        builder.AddXmlComment("RoamingTypeOpCodes");
        builder.AppendLine("public uint[] RoamingTypeOpCodes() => _roamingTypeOpCodes;");
        builder.AppendLine();
        builder.AddXmlComment("RoamingTypes");
        builder.AppendLine("public int[] RoamingTypes() => _roamingTypes;");
        // 结束类和命名空间
        builder.EndClass();
        builder.EndNamespace();
        // 输出源代码
        context.AddSource($"{markerClassName}.g.cs", builder.ToString());
    }

    #endregion

    #region ResponseTypeRegistrarCode

    private static void GenerateResponseTypeRegistrarCode(SourceProductionContext context, AssemblyInfo compilation,
        ImmutableArray<NetworkProtocolInfo> networkProtocolInfos)
    {
        var markerClassName = compilation.GetAssemblyName("ResponseTypeRegistrar", out var assemblyName, out _);
        // 过滤掉纯数据类，只保留协议消息类型，并且有 ResponseType 的
        var requestList = networkProtocolInfos
            .Where(d => d.ResponseType != null)
            .ToList();
        var builder = new SourceCodeBuilder();
        // 添加文件头
        builder.AppendLine(GeneratorConstants.AutoGeneratedHeader);
        // 添加 using
        builder.AddUsings(
            "System",
            "System.Collections.Generic",
            "Fantasy.Assembly",
            "System.Runtime.CompilerServices"
        );
        builder.AppendLine();
        // 开始命名空间
        builder.BeginDefaultNamespace();
        // 开始类定义（实现 IResponseTypeRegistrar 接口）
        builder.AddXmlComment($"Auto-generated ResponseTypeRegistrar class for {assemblyName}");
        builder.BeginClass(markerClassName, "internal sealed", "global::Fantasy.Assembly.IResponseTypeRegistrar");
        builder.AppendLine("public string SourceGeneratorName { get; } = \"ResponseTypeRegistrar\";");
        builder.AppendLine();
        builder.AppendLine("private readonly uint[] _opCodes;");
        builder.AppendLine("private readonly global::System.Type[] _responseTypes;");
        builder.AppendLine("private readonly global::System.Func<global::Fantasy.Network.IResponse>[] _responseFactories;");
        builder.AppendLine();
        var sceneGroups = new SceneGroups();
        builder.BeginMethod($"public {markerClassName}()");
        if (requestList.Count == 0)
        {
            builder.AppendLine("_opCodes = Array.Empty<uint>();");
            builder.AppendLine("_responseTypes = Array.Empty<global::System.Type>();");
            builder.AppendLine("_responseFactories = Array.Empty<global::System.Func<global::Fantasy.Network.IResponse>>();");
        }
        else
        {
            builder.AppendLine($"_opCodes = new uint[{requestList.Count}];");
            builder.AppendLine($"_responseTypes = new global::System.Type[{requestList.Count}];");
            builder.AppendLine($"_responseFactories = new global::System.Func<global::Fantasy.Network.IResponse>[{requestList.Count}];");
            for (var i = 0; i < requestList.Count; i++)
            {
                var request = requestList[i];
                sceneGroups.Add(request.Scene, i);
                builder.AppendLine($"_opCodes[{i}] = {request.OpCode};");
                builder.AppendLine($"_responseTypes[{i}] = typeof({request.ResponseType});");
                builder.AppendLine($"_responseFactories[{i}] = static () => {request.ResponseFactory};");
            }
        }
        sceneGroups.WriteInitialization(builder);
        builder.EndMethod();
        builder.AppendLine();
        sceneGroups.WriteProtocolMembers(builder);
        builder.AppendLine();
        builder.AddXmlComment("OpCodes");
        builder.AppendLine("public uint[] OpCodes() => _opCodes;");
        builder.AppendLine();
        builder.AddXmlComment("Types");
        builder.AppendLine("public global::System.Type[] Types() => _responseTypes;");
        builder.AppendLine();
        builder.AddXmlComment("ResponseFactories");
        builder.AppendLine("public global::System.Func<global::Fantasy.Network.IResponse>[] ResponseFactories() => _responseFactories;");
        // 结束类和命名空间
        builder.EndClass();
        builder.EndNamespace();
        // 输出源代码
        context.AddSource($"{markerClassName}.g.cs", builder.ToString());
    }

    #endregion
    
    #region ProtoBufDelegates

    private static void GenerateProtoBufDelegates(SourceProductionContext context, AssemblyInfo compilation, ImmutableArray<NetworkProtocolInfo> networkProtocolInfos)
    {
        // 处理有 ProtoContract 特性的类型（包括协议消息和纯数据类）
        var protoBufInfoList = networkProtocolInfos
            .Where(info => info.HasProtoContract)
            .ToList();
        var protoBufDelegatesClassName = compilation.GetAssemblyName("ProtoBufDelegates", out var assemblyName, out _);
        var builder = new SourceCodeBuilder();
        
        // 添加文件头
        builder.AppendLine(GeneratorConstants.AutoGeneratedHeader);
        
        // 添加 using
        builder.AddUsings(
            "System",
            "System.Buffers",
            "LightProto",
            "Fantasy.Assembly",
            "Fantasy.Serialize"
        );
        builder.AppendLine();
        
        // 开始命名空间
        builder.BeginDefaultNamespace();
        builder.AddXmlComment($"Auto-generated ProtoBuf dispatcher registrar for IL2CPP compatibility - {assemblyName}");
        builder.BeginClass(protoBufDelegatesClassName, "internal sealed", "IProtoBufSerializeRegistrar");

        builder.AppendLine("public string SourceGeneratorName { get; } = \"ProtoBuf\";");
        builder.AppendLine();
        builder.AppendLine("private readonly global::System.RuntimeTypeHandle[] _typeHandles;");
        builder.AppendLine();
        builder.AppendLine("private readonly global::System.Action<global::System.Buffers.IBufferWriter<byte>, global::Fantasy.Network.IMessage>[] _serializeDelegates;");
        builder.AppendLine();
        builder.AppendLine("private readonly global::System.Func<global::System.IO.Stream, global::Fantasy.Network.IMessage>[] _deserializeDelegates;");
        builder.AppendLine();
        
        var sceneGroups = new SceneGroups();
        var roamingResponses = new HashSet<string>(networkProtocolInfos
            .Where(static info => info.RoamingType != null && info.ResponseType != null)
            .Select(static info => info.ResponseType!));
        var typeHandlesBuilder = new SourceCodeBuilder(3);
        var serializeBuilder = new SourceCodeBuilder(3);
        var deserializeBuilder = new SourceCodeBuilder(3);

        if (protoBufInfoList.Count == 0)
        {
            typeHandlesBuilder.AppendLine("_typeHandles = Array.Empty<global::System.RuntimeTypeHandle>();");
            serializeBuilder.AppendLine("_serializeDelegates = Array.Empty<global::System.Action<global::System.Buffers.IBufferWriter<byte>, global::Fantasy.Network.IMessage>>();");
            deserializeBuilder.AppendLine("_deserializeDelegates = Array.Empty<global::System.Func<global::System.IO.Stream, global::Fantasy.Network.IMessage>>();");
        }
        else
        {
            typeHandlesBuilder.AppendLine($"_typeHandles = new global::System.RuntimeTypeHandle[{protoBufInfoList.Count}];");
            serializeBuilder.AppendLine($"_serializeDelegates = new global::System.Action<global::System.Buffers.IBufferWriter<byte>, global::Fantasy.Network.IMessage>[{protoBufInfoList.Count}];");
            deserializeBuilder.AppendLine($"_deserializeDelegates = new global::System.Func<global::System.IO.Stream, global::Fantasy.Network.IMessage>[{protoBufInfoList.Count}];");
            
            for (var i = 0; i < protoBufInfoList.Count; i++)
            {
                var protoBufInfo = protoBufInfoList[i];
                // 漫游请求的响应对所有 Scene 可见：路由不可用时，Gate 要替目标端序列化一个错误响应发给客户端。
                sceneGroups.Add(roamingResponses.Contains(protoBufInfo.FullName) ? null : protoBufInfo.Scene, i);
                
                typeHandlesBuilder.AppendLine($"_typeHandles[{i}] = typeof({protoBufInfo.FullName}).TypeHandle;");
                serializeBuilder.AppendLine($"_serializeDelegates[{i}] = (buffer, message) => Serializer.Serialize<{protoBufInfo.FullName}>(buffer, ({protoBufInfo.FullName})message);");
                // 走 ProtoBufSerialize.DeserializeFromStream：数据在 MemoryStream 里时直接在其数组上解析，不分配读取器。
                deserializeBuilder.AppendLine($"_deserializeDelegates[{i}] = (buffer) => global::Fantasy.Serialize.ProtoBufSerialize.DeserializeFromStream<{protoBufInfo.FullName}>(buffer);");
            }
        }
        
        // 生成构造方法
        builder.AppendLine();
        builder.AddXmlComment("Constructor method");
        builder.BeginMethod($"public {protoBufDelegatesClassName}()");
        builder.Append(typeHandlesBuilder.ToString());
        builder.AppendLine();
        builder.Append(serializeBuilder.ToString());
        builder.AppendLine();
        builder.Append(deserializeBuilder.ToString());
        builder.AppendLine();
        sceneGroups.WriteInitialization(builder);
        builder.EndMethod();
        builder.AppendLine();
        sceneGroups.WriteProtocolMembers(builder);
        builder.AppendLine();
        
        // 生成 TypeHandles 方法
        builder.AddXmlComment("TypeHandles");
        builder.BeginMethod("public global::System.RuntimeTypeHandle[] TypeHandles()");
        builder.AppendLine("return _typeHandles;");
        builder.EndMethod();
        builder.AppendLine();
        
        // 生成 SerializeDelegates 方法
        builder.AddXmlComment("SerializeDelegates");
        builder.BeginMethod("public global::System.Action<global::System.Buffers.IBufferWriter<byte>, global::Fantasy.Network.IMessage>[] SerializeDelegates()");
        builder.AppendLine("return _serializeDelegates;");
        builder.EndMethod();
        builder.AppendLine();
        
        // 生成 DeserializeDelegates 方法
        builder.AddXmlComment("DeserializeDelegates");
        builder.BeginMethod("public global::System.Func<global::System.IO.Stream, global::Fantasy.Network.IMessage>[] DeserializeDelegates()");
        builder.AppendLine("return _deserializeDelegates;");
        builder.EndMethod();
        builder.AppendLine();
        
        // 结束类和命名空间
        builder.EndClass();
        builder.EndNamespace();
        
        // 输出源代码
        context.AddSource($"{protoBufDelegatesClassName}.g.cs", builder.ToString());
    }

    #endregion
    
    private static uint? TryGetUIntMethodReturnValue(Compilation compilation, IMethodSymbol? methodSymbol)
    {
        if (methodSymbol == null)
        {
            return null;
        }

        foreach (var syntaxReference in methodSymbol.DeclaringSyntaxReferences)
        {
            if (syntaxReference.GetSyntax() is not MethodDeclarationSyntax methodSyntax)
            {
                continue;
            }

            ExpressionSyntax? expression = methodSyntax.ExpressionBody?.Expression;
            if (expression == null && methodSyntax.Body != null)
            {
                expression = methodSyntax.Body.DescendantNodes()
                    .OfType<ReturnStatementSyntax>()
                    .Select(static statement => statement.Expression)
                    .FirstOrDefault(static expressionNode => expressionNode != null);
            }

            if (expression == null)
            {
                continue;
            }

            var syntaxTree = methodSyntax.SyntaxTree;
            if (!compilation.ContainsSyntaxTree(syntaxTree))
            {
                continue;
            }

            var semanticModel = compilation.GetSemanticModel(syntaxTree);
            var symbolInfo = semanticModel.GetSymbolInfo(expression);
            if (symbolInfo.Symbol is IFieldSymbol fieldSymbol && fieldSymbol.IsConst && fieldSymbol.ConstantValue is uint constValue)
            {
                return constValue;
            }

            var constantValue = semanticModel.GetConstantValue(expression);
            if (constantValue.HasValue && constantValue.Value is uint uintValue)
            {
                return uintValue;
            }
        }

        return null;
    }
}
