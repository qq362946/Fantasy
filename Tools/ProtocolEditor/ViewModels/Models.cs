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

    public EditorTab(string path)
    {
        _path = path;
        Document = new TextDocument(File.ReadAllText(path));
        Document.UndoStack.ClearAll();
        Document.TextChanged += (_, _) => IsModified = true;
    }

    public string Name => System.IO.Path.GetFileName(Path);
    public TextDocument Document { get; }
    public int CaretOffset { get; set; }
    public List<Diagnostic> Diagnostics { get; set; } = [];

    partial void OnPathChanged(string value) => OnPropertyChanged(nameof(Name));

    public void Save()
    {
        File.WriteAllText(Path, Document.Text);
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
/// 本机状态：上次打开的工作区和标签页，保存在用户目录下。
/// </summary>
public sealed class LocalState
{
    public string Workspace { get; set; } = string.Empty;
    public List<string> OpenFiles { get; set; } = [];
    public string ActiveFile { get; set; } = string.Empty;
}
