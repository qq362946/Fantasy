using System.Text.RegularExpressions;
using Fantasy.ProtocolExport;
using Spectre.Console;

namespace Fantasy.ProtocolEditor.Services;

public sealed record Diagnostic(string File, int Line, string Message)
{
    public string Location => Line > 0 ? $"{Path.GetFileName(File)}:{Line}" : Path.GetFileName(File);
}

public sealed record ExportRequest(bool IsServer, string Language, string Directory);

/// <summary>
/// 编辑器和命令行共用一套解析、校验与导出逻辑，这里只做调用和结果转换。
/// </summary>
public static partial class ProtocolService
{
    private static readonly string ScratchFile = Path.Combine(Path.GetTempPath(), $"fantasy-protocol-editor-{Environment.ProcessId}.proto");

    [GeneratedRegex(@"^\((\d+)\):*\s*(.*)$", RegexOptions.Singleline)]
    private static partial Regex LocationRegex();

    public static string[] Languages()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Templates");
        return Directory.Exists(root) ? Directory.GetDirectories(root).Select(d => Path.GetFileName(d)!).Order().ToArray() : [];
    }

    /// <summary>
    /// 校验编辑器里尚未保存的文本。解析器只认文件路径，所以先写到临时文件。
    /// 同目录（Outer/Inner）的其他文件一起参与校验，Outer 和 Inner 之间也查重名，规则与导出时一致。
    /// </summary>
    /// <param name="roamingTypes">RoamingType.conf 里的名称，用于检查漫游协议引用的 RoamingType 是否存在。</param>
    /// <param name="messageNames">同目录所有消息名（含当前未保存的文本），用于给 Response 引用着色；当前文本解析失败时为 null。</param>
    public static List<Diagnostic> Validate(string workspace, string filePath, string text, IReadOnlySet<string> roamingTypes, out HashSet<string>? messageNames)
    {
        var diagnostics = new List<Diagnostic>();
        messageNames = null;
        var scope = Path.GetRelativePath(workspace, filePath).Split(Path.DirectorySeparatorChar)[0];
        try
        {
            File.WriteAllText(ScratchFile, text);
            if (!new ProtocolFileRuntime().TryParse(ScratchFile, out var current))
            {
                return diagnostics;
            }

            // 其他文件先进校验器，重名就会报在当前文件上。
            var validator = new ProtocolValidatorRuntime();
            var names = new HashSet<string>();
            foreach (var other in ParseScope(workspace, scope, filePath).Append(current))
            {
                foreach (var message in other.Messages.Values)
                {
                    names.Add(message.Name);
                    validator.Validate(message);
                }

                foreach (var @enum in other.Enums)
                {
                    validator.Validate(@enum);
                }
            }

            messageNames = names;
            diagnostics.AddRange(validator.Errors
                .Where(error => error.StartsWith(ScratchFile, StringComparison.Ordinal))
                .Select(error => ToDiagnostic(filePath, error.Replace(workspace + Path.DirectorySeparatorChar, ""))));

            // 导出工具不检查引用是否存在，写错要到编译生成代码时才发现，这里提前报出来。
            foreach (var message in current.Messages.Values)
            {
                // 把接口名当成 Response 的情况校验器已经报过了。
                var response = message.ResponseType;
                if (!string.IsNullOrWhiteSpace(response) && !names.Contains(response) && InterfaceCompletion.All.All(i => i.Text != response))
                {
                    diagnostics.Add(new Diagnostic(filePath, message.SourceLineNumber, $"Response message '{response}' is not defined in {scope}"));
                }

                // 解析器存的是完整名 Fantasy.RoamingType.Xxx。
                var roaming = message.RoamingType?.Split('.')[^1];
                if (!string.IsNullOrWhiteSpace(roaming) && !roamingTypes.Contains(roaming))
                {
                    diagnostics.Add(new Diagnostic(filePath, message.SourceLineNumber, $"RoamingType '{roaming}' is not defined in RoamingType.conf"));
                }
            }

            // 服务端把 Outer 和 Inner 生成到同一个 namespace 下，两边不能重名。
            var otherScope = scope switch { "Outer" => "Inner", "Inner" => "Outer", _ => null };
            if (otherScope != null)
            {
                var defined = new Dictionary<string, string>();
                foreach (var other in ParseScope(workspace, otherScope, null))
                {
                    foreach (var message in other.Messages.Values)
                    {
                        defined.TryAdd(message.Name, $"{Path.GetRelativePath(workspace, message.SourceFile)}({message.SourceLineNumber})");
                    }

                    foreach (var @enum in other.Enums)
                    {
                        defined.TryAdd(@enum.Name, $"{Path.GetRelativePath(workspace, @enum.SourceFilePath)}({@enum.SourceLineNumber})");
                    }
                }

                var types = current.Messages.Values.Select(m => (m.Name, Line: m.SourceLineNumber))
                    .Concat(current.Enums.Select(e => (e.Name, Line: e.SourceLineNumber)));
                foreach (var (name, line) in types)
                {
                    if (defined.TryGetValue(name, out var location))
                    {
                        diagnostics.Add(new Diagnostic(filePath, line, $"'{name}' is already defined in {otherScope} at {location}"));
                    }
                }
            }
        }
        catch (Exception e)
        {
            // 解析器遇到第一处格式错误就抛异常，其余异常同样按诊断展示。
            diagnostics.Add(ToDiagnostic(filePath, e.Message));
        }

        return diagnostics.OrderBy(diagnostic => diagnostic.Line).ToList();
    }

    /// <summary>
    /// 解析某个作用域目录下已保存的协议文件，跳过正在编辑的文件和本身就解析不了的文件（它们的错误打开时会单独显示）。
    /// </summary>
    private static IEnumerable<ParseResult> ParseScope(string workspace, string scope, string? exclude)
    {
        var directory = Path.Combine(workspace, scope);
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        foreach (var file in Directory.GetFiles(directory, "*.proto", SearchOption.AllDirectories).Where(file => file != exclude).Order(StringComparer.Ordinal))
        {
            ParseResult result;
            try
            {
                if (!new ProtocolFileRuntime().TryParse(file, out result))
                {
                    continue;
                }
            }
            catch (Exception)
            {
                continue;
            }

            yield return result;
        }
    }

    private static Diagnostic ToDiagnostic(string filePath, string error)
    {
        if (error.StartsWith(ScratchFile, StringComparison.Ordinal))
        {
            var match = LocationRegex().Match(error[ScratchFile.Length..]);
            if (match.Success)
            {
                return new Diagnostic(filePath, int.Parse(match.Groups[1].Value), match.Groups[2].Value.Trim());
            }
        }

        return new Diagnostic(filePath, 0, error.Replace(ScratchFile, Path.GetFileName(filePath)));
    }

    /// <summary>
    /// 直接调用命令行导出工具的入口，把它的控制台输出收集起来返回。
    /// </summary>
    public static async Task<(bool Success, string Log)> ExportAsync(string workspace, IEnumerable<ExportRequest> targets)
    {
        var args = new List<string> { "-p", workspace };
        foreach (var target in targets)
        {
            args.Add("-o");
            args.Add($"{(target.IsServer ? "s" : "c")}:{target.Language}={Path.GetFullPath(target.Directory, workspace)}");
        }

        var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer)
        });

        var code = await Task.Run(() => new ProtocolExportCommand().Parse(args).InvokeAsync());
        return (code == 0, writer.ToString().Trim());
    }
}
