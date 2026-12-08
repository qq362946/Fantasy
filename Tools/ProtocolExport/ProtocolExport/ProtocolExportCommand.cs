using System.CommandLine;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fantasy.Network.Message;
using Fantasy.ProtocolExport.Models;
using Spectre.Console;
#pragma warning disable CS8604 // Possible null reference argument.

namespace Fantasy.ProtocolExport;

public sealed class ProtocolExportCommand : RootCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private static readonly Regex MemoryPackFieldAttribute = new(
        @"(?:\[|,)\s*(?:global::)?(?:MemoryPack\.)?MemoryPack(AllowSerialize|Ignore)(?:Attribute)?\b");

    // 版本号来自 Tools/Directory.Build.props，和 ProtocolEditor 共用；--version 输出的也是它。
    private static readonly string Version =
        typeof(ProtocolExportCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public ProtocolExportCommand() : base($"Fantasy next 网络协议导出工具 {Version}")
    {
        var protocolOption = new Option<string>("--protocol", "-p")
        {
            Description = "网络协议所在的位置",
            DefaultValueFactory = _ => string.Empty
        };
        
        var outputOption = new Option<string[]>("--output", "-o")
        {
            HelpName = "destination:language=directory",
            Description = "输出目标，可重复传入，例如 -o c:cs=../Client/Gen -o s:cs=../Server/Gen",
            DefaultValueFactory = _ => [],
            AllowMultipleArgumentsPerToken = true
        };

        Add(protocolOption);
        Add(outputOption);

        SetAction(async context =>
        {
            var protocolRootDirectory = context.GetValue(protocolOption);
            var outputValues = context.GetValue(outputOption) ?? [];
            
            try
            {
                if (string.IsNullOrWhiteSpace(protocolRootDirectory) || !Directory.Exists(protocolRootDirectory))
                {
                    throw new DirectoryNotFoundException($"协议目录 '{protocolRootDirectory}' 不存在。");
                }
                
                var outerProtocolPath = Path.Combine(protocolRootDirectory, "Outer");
        
                if (!Directory.Exists(outerProtocolPath))
                {
                    throw new DirectoryNotFoundException($"{outerProtocolPath} directory not found at Outer");
                }
                
                var innerProtocolPath = Path.Combine(protocolRootDirectory, "Inner");
                if (!Directory.Exists(innerProtocolPath))
                {
                    throw new DirectoryNotFoundException($"{innerProtocolPath} directory not found at Inner");
                }

                await Export(protocolRootDirectory, outputValues);
                return 0;
            }
            catch (Exception e)
            {
                AnsiConsole.MarkupLine($"[red]errors:[/] {Markup.Escape(e.Message)}");
                return 1;
            }
        });
    }
    
    private async Task Export(string protocolRootDirectory, string[] outputValues)
    {
        var codeGenerationInfo = ParseOutputTargets(outputValues);
        var roamingTypes = ParseRoamingTypeConfig(protocolRootDirectory);

        // 先把两个作用域都解析、校验完，全部通过后才保存 OpCode 缓存和写文件，失败时不留下半套输出。
        var outerParseTask = Task.Run(() => ParserProtocolFile(protocolRootDirectory, ProtocolScope.Outer, SerializationLibrary.ProtoBuf));
        var innerParseTask = codeGenerationInfo.ReadServer
            ? Task.Run(() => ParserProtocolFile(protocolRootDirectory, ProtocolScope.Inner, SerializationLibrary.MemoryPack))
            : null;

        var (outerProtocolFile, outerOpCodeCache) = await outerParseTask;
        var innerProtocolFile = default(ProtocolFile);
        var innerOpCodeCache = default(OpCodeCacheRuntime);
        string[] embeddedOuterMessages = [];
        if (innerParseTask != null)
        {
            (innerProtocolFile, innerOpCodeCache) = await innerParseTask;
            ValidateScopeConflicts(outerProtocolFile, innerProtocolFile);
            embeddedOuterMessages = FindEmbeddedOuterMessages(outerProtocolFile, innerProtocolFile);
        }

        await outerOpCodeCache.SaveOpCodeCache();
        if (innerOpCodeCache != null)
        {
            await innerOpCodeCache.SaveOpCodeCache();
        }

        var outerProtocolTask = Task.Run(async () =>
        {
            var protocolFile = outerProtocolFile;

            foreach (var target in codeGenerationInfo.CodeGenerationTarget)
            {
                await GenerateProtocolFiles(target, protocolFile, ProtocolScope.Outer);
                var roamingTypePath = Path.Combine(target.OutputDirectory, "RoamingType.cs");

                // 漫游类型只有服务端用：客户端按 OpCode 收发，不关心一条协议是不是漫游的、漫游到哪一类 Scene。
                if (target.Destination == Destination.Client)
                {
                    // 以前的版本给客户端也导出过这个文件，清掉留下来的那一份（只删自己生成的）。
                    if (File.Exists(roamingTypePath) && (await File.ReadAllTextAsync(roamingTypePath)).StartsWith("// <auto-generated", StringComparison.Ordinal))
                    {
                        File.Delete(roamingTypePath);
                    }

                    continue;
                }

                var roamingContent = TemplateHelper.RenderTemplate(target.Language, "roaming_type.sbn", new { RoamingTypes = roamingTypes });
                await File.WriteAllTextAsync(roamingTypePath, roamingContent);
            }

            return protocolFile.Messages.Count;
        });

        var innerProtocolTask = Task.FromResult(0);
        if (innerProtocolFile != null)
        {
            innerProtocolTask = Task.Run(async () =>
            {
                var protocolFile = innerProtocolFile;

                foreach (var target in codeGenerationInfo.CodeGenerationTarget)
                {
                    if (target.Destination == Destination.Server)
                    {
                        await GenerateProtocolFiles(target, protocolFile, ProtocolScope.Inner, embeddedOuterMessages);
                    }
                }

                return protocolFile.Messages.Count;
            });
        }

        var counts = await Task.WhenAll(outerProtocolTask, innerProtocolTask);
        var outerProtocolCount = counts[0];
        var innerProtocolCount = counts[1];

        var table = new Table()
            .RoundedBorder()
            .BorderColor(Color.Grey)
            .ShowRowSeparators()
            .Expand();
        table.AddColumn(new TableColumn("[bold]Target[/]").NoWrap());
        table.AddColumn(new TableColumn("[bold]Protocols[/]").NoWrap());
        table.AddColumn("[bold]Output Directory[/]");

        foreach (var target in codeGenerationInfo.CodeGenerationTarget)
        {
            var isServer = target.Destination == Destination.Server;
            var destination = isServer ? "Server" : "Client";
            var protocolCount = outerProtocolCount + (isServer ? innerProtocolCount : 0);
            var scopeCounts = isServer
                ? $"Outer {outerProtocolCount}\nInner {innerProtocolCount}"
                : $"Outer {outerProtocolCount}";

            table.AddRow(
                new Markup($"[bold cyan]{destination}[/]\n[dim]{Markup.Escape(target.Language)}[/]"),
                new Markup($"[bold green]{protocolCount}[/]\n[dim]{scopeCounts}[/]"),
                new Text(target.OutputDirectory) { Overflow = Overflow.Fold });
        }

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[bold green]Protocol export succeeded[/]").LeftJustified().RuleStyle("grey"));
        AnsiConsole.MarkupLine($"[dim]Output targets: {codeGenerationInfo.CodeGenerationTarget.Count} · Counts are based on message definitions[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
    }

    private static async Task GenerateProtocolFiles(CodeGenerationTarget target, ProtocolFile protocolFile,
        ProtocolScope protocolScope, string[]? embeddedOuterMessages = null)
    {
        var scopeName = protocolScope.ToString();
        var model = new
        {
            ProtocolFile = protocolFile,
            ProtocolScope = scopeName,
            EmbeddedOuterMessages = embeddedOuterMessages ?? [],
            IsClient = target.Destination == Destination.Client,
            IsProtoBuf = protocolFile.SerializationLibrary == SerializationLibrary.ProtoBuf
        };
        var opcodeContent = TemplateHelper.RenderTemplate(target.Language, "opcode.sbn", model);
        var enumContent = TemplateHelper.RenderTemplate(target.Language, "enum.sbn", model);
        var messageTemplate = protocolScope == ProtocolScope.Inner ? "inner_message.sbn" : "outer_message.sbn";
        var messageContent = TemplateHelper.RenderTemplate(target.Language, messageTemplate, model);

        Directory.CreateDirectory(target.OutputDirectory);
        await File.WriteAllTextAsync(Path.Combine(target.OutputDirectory, $"{scopeName}Opcode.cs"), opcodeContent);
        await File.WriteAllTextAsync(Path.Combine(target.OutputDirectory, $"{scopeName}Enum.cs"), enumContent);
        await File.WriteAllTextAsync(Path.Combine(target.OutputDirectory, $"{scopeName}Message.cs"), messageContent);

        // 客户端：每条可以发给服务器的协议生成一个同名的扩展方法，session.C2G_Login(account) 这样用。
        if (model.IsClient && protocolScope == ProtocolScope.Outer)
        {
            var helperContent = TemplateHelper.RenderTemplate(target.Language, "outer_helper.sbn", model);
            await File.WriteAllTextAsync(Path.Combine(target.OutputDirectory, $"{scopeName}MessageHelper.cs"), helperContent);
        }
    }
    
    private CodeGenerationInfo ParseOutputTargets(IReadOnlyList<string> values)
    {
        var readClient = false;
        var readServer = false;
            
        var targets = new List<CodeGenerationTarget>();
        var seenDestinations = new HashSet<(Destination Destination, string Directory)>();

        foreach (var value in values)
        {
            var equalsIndex = value.IndexOf('=');
            if (equalsIndex <= 0 || equalsIndex == value.Length - 1)
            {
                throw new ArgumentException($"无效的 -o 参数 '{value}'。格式应为 destination:language=directory。");
            }

            var selector = value[..equalsIndex].Trim();
            var directory = value[(equalsIndex + 1)..].Trim();
            var colonIndex = selector.IndexOf(':');
            if (colonIndex <= 0 || colonIndex == selector.Length - 1)
            {
                throw new ArgumentException($"无效的 -o 参数 '{value}'。格式应为 destination:language=directory。");
            }

            Destination destination;
            switch (selector[..colonIndex].Trim().ToLowerInvariant())
            {
                case "c":
                {
                    readClient = true;
                    destination = Destination.Client;
                    break;
                }
                case "s":
                {
                    readServer = true;
                    destination = Destination.Server;
                    break;
                }
                default:
                {
                    throw new ArgumentException($"未知输出目标 '{selector[..colonIndex]}'，可选值为 c(客户端) 或 s(服务器端)。");
                }
            }
            
            var language = selector[(colonIndex + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(language))
            {
                throw new ArgumentException($"-o 参数 '{value}' 的语言不能为空。");
            }
            TemplateHelper.ValidateTemplate(language, includeInner: destination == Destination.Server);
            
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException($"'{destination}' 输出目录不能为空。");
            }
            
            var fullDirectory = Path.GetFullPath(directory);
            if (!seenDestinations.Add((destination, fullDirectory)))
            {
                throw new ArgumentException($"输出目标 '{destination}' 重复指向目录 '{fullDirectory}'，请为每份输出指定不同目录。");
            }
            
            targets.Add(new CodeGenerationTarget(destination, language, fullDirectory));
        }

        if (targets.Count == 0)
        {
            throw new InvalidOperationException("至少需要配置一条输出目标，请使用 -o destination:language=directory。");
        }

        return new CodeGenerationInfo(targets, readClient, readServer);
    }
    
    private static (ProtocolFile ProtocolFile, OpCodeCacheRuntime OpCodeCache) ParserProtocolFile(string protocolRootDirectory, ProtocolScope protocolScope, SerializationLibrary serializationLibrary)
    {
        var protocolDirectory = Path.Combine(protocolRootDirectory, $"{protocolScope.ToString()}");
        var files = Directory.GetFiles(
                protocolDirectory, "*.proto", SearchOption.AllDirectories)
            .OrderBy(f => Path.GetRelativePath(protocolDirectory, f), StringComparer.Ordinal);
        
        var protocolFile = new ProtocolFile { SerializationLibrary = serializationLibrary };
        // 同一个作用域的所有文件共用一个校验器，才能查出跨文件的重名。
        var protocolValidatorRuntime = new ProtocolValidatorRuntime();
        
        foreach (var file in files)
        {
            // 解析协议文件
            if (!new ProtocolFileRuntime().TryParse(file, out var parseResult))
            {
                continue;
            }
            
            // 验证消息格式
            foreach (var (name, messageDefinition) in parseResult.Messages)
            {
                messageDefinition.NetworkProtocol = parseResult.NetworkProtocol;
                if (!protocolValidatorRuntime.Validate(messageDefinition))
                {
                    continue;
                }
                protocolFile.Messages.Add(name, messageDefinition);
            }
            
            // 验证所有Enum
            foreach (var @enum in parseResult.Enums)
            {
                protocolValidatorRuntime.Validate(@enum);
            }
            
            // 收集Enums
            protocolFile.Enums.AddRange(parseResult.Enums);
        }

        // 所有文件都校验完再报错，一次列出全部问题。
        if (protocolValidatorRuntime.HasError)
        {
            throw ValidationFailed(protocolValidatorRuntime.Errors);
        }
        
        // 为所有需要 OpCode 的消息生成 OpCode
        var opCodeCacheRuntime = new OpCodeCacheRuntime(protocolDirectory, protocolScope);
        foreach (var messageDefinition in protocolFile.Messages.Values.OrderBy(message => message.Name, StringComparer.Ordinal))
        {
            if (!messageDefinition.HasOpCode)
            {
                continue;
            }

            messageDefinition.OpCode = opCodeCacheRuntime.Generate(messageDefinition);
            protocolFile.OpCodeFields.Add(messageDefinition.OpCode);
        }
        
        return (protocolFile, opCodeCacheRuntime);
    }

    /// <summary>
    /// 服务端把 Outer 和 Inner 生成到同一个 namespace Fantasy 下，两边重名会编译失败。
    /// </summary>
    private static void ValidateScopeConflicts(ProtocolFile outer, ProtocolFile inner)
    {
        var outerNames = DefinedTypes(outer).ToDictionary(type => type.Name, type => type.Location);
        var errors = DefinedTypes(inner)
            .Where(type => outerNames.ContainsKey(type.Name))
            .Select(type => $"{type.Location}: '{type.Name}' is already defined in Outer at {outerNames[type.Name]}")
            .ToList();

        if (errors.Count > 0)
        {
            throw ValidationFailed(errors);
        }
    }

    private static IEnumerable<(string Name, string Location)> DefinedTypes(ProtocolFile protocolFile) =>
        protocolFile.Messages.Values.Select(message => (message.Name, $"{message.SourceFile}({message.SourceLineNumber})"))
            .Concat(protocolFile.Enums.Select(@enum => (@enum.Name, $"{@enum.SourceFilePath}({@enum.SourceLineNumber})")));

    private static string[] FindEmbeddedOuterMessages(ProtocolFile outer, ProtocolFile inner)
    {
        var embeddedMessages = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var message in inner.Messages.Values)
        {
            var hasAllowSerialize = false;
            var isIgnored = false;
            foreach (var field in message.Fields)
            {
                if (field.CustomTextLine is { } customText)
                {
                    // '#' 属性行由解析器保留为独立条目，作用于后面的字段。
                    foreach (Match attribute in MemoryPackFieldAttribute.Matches(customText))
                    {
                        hasAllowSerialize |= attribute.Groups[1].Value == "AllowSerialize";
                        isIgnored |= attribute.Groups[1].Value == "Ignore";
                    }
                    continue;
                }

                var type = (field.IsMap ? field.MapValueType : field.Type).TrimEnd('?');
                if (!isIgnored && outer.Messages.ContainsKey(type))
                {
                    embeddedMessages.Add(type);
                    field.NeedsMemoryPackAllowSerialize = !hasAllowSerialize;
                }
                hasAllowSerialize = false;
                isIgnored = false;
            }
        }
        return embeddedMessages.ToArray();
    }

    private static InvalidOperationException ValidationFailed(IReadOnlyCollection<string> errors) =>
        new($"协议校验失败（{errors.Count} 项）：{Environment.NewLine}" +
            string.Join(Environment.NewLine, errors.Select(error => $"- {error}")));

    private IReadOnlyList<RoamingTypeConfig> ParseRoamingTypeConfig(string protocolDirectory)
    {
        var roamingTypePath = Path.Combine(protocolDirectory, "RoamingType.conf");
        
        if (!File.Exists(roamingTypePath))
        {
            throw new FileNotFoundException($"RoamingType.Config was not found: {roamingTypePath}", roamingTypePath);
        }

        List<RoamingTypeConfig>? configs;
        
        try
        {
            configs = JsonSerializer.Deserialize<List<RoamingTypeConfig>>(File.ReadAllText(roamingTypePath), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new JsonException($"RoamingType.Config JSON格式错误，文件: '{roamingTypePath}'。{Environment.NewLine}{ex.Message}", ex);
        }

        if (configs is null)
        {
            throw new JsonException($"RoamingType.Config must contain a JSON array: {roamingTypePath}");
        }

        var roamingTypes = new HashSet<string>();
        
        for (var i = 0; i < configs.Count; i++)
        {
            var config = configs[i];
            if (config is null)
            {
                throw new JsonException($"RoamingType.Config item at index {i} cannot be null: {roamingTypePath}");
            }

            if (string.IsNullOrWhiteSpace(config.Name))
            {
                throw new JsonException($"RoamingType.Config item at index {i} must have a non-empty 'name': {roamingTypePath}");
            }

            if (config.Value <= 10000)
            {
                throw new JsonException(
                    $"RoamingType.Config 中定义的 value 必须大于 10000（框架内部保留），当前值: {config.Value}，name: '{config.Name}'，索引: {i}，文件: '{roamingTypePath}'。");
            }
            
            if (!roamingTypes.Add(config.Name))
            {
                throw new JsonException(
                    $"RoamingType.Config 中存在重复的 name '{config.Name}'，索引: {i}，文件: '{roamingTypePath}'。");
            }
        }

        return configs;
    }
}
