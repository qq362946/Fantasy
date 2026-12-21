using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using Fantasy.ProtocolEditor.Services;

namespace Fantasy.ProtocolEditor.ViewModels;

public sealed class FileNode(string path, bool isFolder)
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);
    public bool IsFolder { get; } = isFolder;
    public ObservableCollection<FileNode> Children { get; } = [];
}

public sealed partial class EditorTab : ObservableObject
{
    [ObservableProperty] private string _path;
    [ObservableProperty] private bool _isModified;

    // 上次从磁盘读到或写入磁盘的内容，用来判断文件是否被外部修改。
    private string _diskText;

    public EditorTab(string path)
    {
        _path = path;
        _diskText = File.ReadAllText(path);
        Document = new TextDocument(_diskText);
        Document.UndoStack.ClearAll();
        Document.TextChanged += (_, _) => IsModified = true;
    }

    public string Name => System.IO.Path.GetFileName(Path);
    public TextDocument Document { get; }
    public int CaretOffset { get; set; }

    /// <summary>
    /// 文件已被外部删除且提示过用户，避免同一次删除反复提示。
    /// </summary>
    public bool IsMissing { get; set; }
    public List<Diagnostic> Diagnostics { get; set; } = [];

    partial void OnPathChanged(string value) => OnPropertyChanged(nameof(Name));

    public void Save()
    {
        _diskText = Document.Text;
        // 文件连同所在目录被外部删除后，保存时重新创建。
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, _diskText);
        IsModified = false;
        IsMissing = false;
    }

    /// <summary>
    /// 磁盘上的内容和上次读写时不一样（被外部修改）时返回新内容，否则返回 null。
    /// </summary>
    public string? ReadExternalChange()
    {
        if (!File.Exists(Path))
        {
            return null;
        }

        var text = File.ReadAllText(Path);
        return text == _diskText ? null : text;
    }

    /// <summary>
    /// 确认已知晓外部修改。reload 为 true 时用磁盘内容替换编辑器内容，否则保留编辑器里的修改。
    /// </summary>
    public void AcceptExternalChange(string text, bool reload)
    {
        _diskText = text;
        if (!reload)
        {
            IsModified = Document.Text != text;
            return;
        }

        // 只替换中间不同的部分，光标和滚动位置才不会跳走。
        var current = Document.Text;
        var limit = Math.Min(current.Length, text.Length);
        var prefix = 0;
        while (prefix < limit && current[prefix] == text[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < limit - prefix && current[^(suffix + 1)] == text[^(suffix + 1)])
        {
            suffix++;
        }

        if (current.Length != text.Length || prefix < current.Length)
        {
            Document.Replace(prefix, current.Length - prefix - suffix, text[prefix..(text.Length - suffix)]);
        }

        IsModified = false;
    }
}

/// <summary>
/// 一条输出目标，对应命令行的 -o destination:language=directory。目录相对工作区保存。
/// </summary>
public sealed partial class ExportTarget : ObservableObject
{
    public static readonly string[] Destinations = ["客户端", "服务端"];

    [ObservableProperty] private string _destination = "Client";
    [ObservableProperty] private string _language = "cs";
    [ObservableProperty] private string _directory = string.Empty;

    [JsonIgnore] public bool IsServer => Destination == "Server";

    [JsonIgnore]
    public int DestinationIndex
    {
        get => IsServer ? 1 : 0;
        set => Destination = value == 1 ? "Server" : "Client";
    }
}

public sealed partial class RoamingEntry : ObservableObject
{
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private int _value;
}

/// <summary>
/// 工作区根目录下的 ProtocolEditor.json，跟协议一起进版本库。
/// </summary>
public sealed class WorkspaceSettings
{
    public List<ExportTarget> Targets { get; set; } = [];
}

/// <summary>
/// 本机状态：用过的工作区、上次打开的工作区和标签页，保存在用户目录下。
/// </summary>
public sealed class LocalState
{
    public string Workspace { get; set; } = string.Empty;
    public List<string> Recent { get; set; } = [];
    public List<string> OpenFiles { get; set; } = [];
    public string ActiveFile { get; set; } = string.Empty;
}
