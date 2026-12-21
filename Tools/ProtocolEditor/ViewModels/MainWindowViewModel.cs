using System.Collections.ObjectModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fantasy.ProtocolEditor.Services;
using Fantasy.ProtocolEditor.Views;
using Fantasy.ProtocolExport.Models;

namespace Fantasy.ProtocolEditor.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private const string SettingsFileName = "ProtocolEditor.json";
    private const string RoamingFileName = "RoamingType.conf";
    private const string RoamingHeader = "// value 必须大于 10000；10000 及以下由框架内部保留。";
    private static readonly string[] ScopeFolders = ["Outer", "Inner"];

    private static readonly string LocalStatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fantasy", "ProtocolEditor", "state.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Window _owner;
    private readonly DispatcherTimer _validateTimer;
    private bool _settingsLoaded;
    private readonly DispatcherTimer _externalTimer;
    private FileSystemWatcher? _watcher;
    private string _treeSnapshot = string.Empty;
    private bool _syncingExternal;
    private bool _externalPending;
    // RoamingType.conf 上次读写时的文件内容，以及当时面板里的条目，用来区分外部修改和面板里未保存的修改。
    private string _roamingDiskText = string.Empty;
    private string _roamingSavedState = string.Empty;
    private bool _roamingMissing;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWorkspace), nameof(WorkspaceName))]
    private string _workspace = string.Empty;

    [ObservableProperty] private EditorTab? _activeTab;
    [ObservableProperty] private FileNode? _selectedNode;
    [ObservableProperty] private bool _isExporting;
    [ObservableProperty] private string _output = string.Empty;
    [ObservableProperty] private string _roamingError = string.Empty;
    [ObservableProperty] private bool _showExplorer = true;
    [ObservableProperty] private bool _showExport;
    [ObservableProperty] private bool _showRoaming;
    [ObservableProperty] private int _bottomTab;
    [ObservableProperty] private string _caretText = string.Empty;

    public MainWindowViewModel(Window owner)
    {
        _owner = owner;
        _validateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _validateTimer.Tick += (_, _) => { _validateTimer.Stop(); ValidateActive(); };
        // 外部工具保存一次文件往往触发好几个事件，攒一下再统一处理。
        _externalTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _externalTimer.Tick += async (_, _) => { _externalTimer.Stop(); await SyncExternalChanges(); };
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasTabs));
        Problems.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(ProblemCount)); OnPropertyChanged(nameof(HasProblems)); };
    }

    /// <summary>
    /// 当前标签页的诊断变化时触发，界面据此重画波浪线。
    /// </summary>
    public event Action? DiagnosticsChanged;

    public ObservableCollection<FileNode> Files { get; } = [];
    public ObservableCollection<EditorTab> Tabs { get; } = [];
    public ObservableCollection<ExportTarget> Targets { get; } = [];
    public ObservableCollection<RoamingEntry> RoamingTypes { get; } = [];
    public ObservableCollection<Diagnostic> Problems { get; } = [];

    /// <summary>
    /// 当前文件所在目录（Outer/Inner）定义的所有消息名，编辑器用来判断 Response 引用是否存在。
    /// </summary>
    public IReadOnlySet<string> MessageNames { get; private set; } = new HashSet<string>();

    public bool IsRoamingType(string name) => RoamingTypes.Any(entry => entry.Name == name);

    public string[] Languages { get; } = ProtocolService.Languages();
    public string[] Destinations => ExportTarget.Destinations;
    public bool HasWorkspace => Workspace.Length > 0;
    public bool HasTabs => Tabs.Count > 0;
    public int ProblemCount => Problems.Count;
    public bool HasProblems => Problems.Count > 0;
    public string WorkspaceName => Path.GetFileName(Workspace.TrimEnd(Path.DirectorySeparatorChar));

    #region 工作区

    public async Task InitializeAsync()
    {
        var state = ReadLocalState();
        var recent = RecentWorkspaces(state);
        // 只有一个工作区就直接打开，多个才让用户选；取消则不打开任何工作区。
        var path = recent.Count > 1 ? await Dialogs.Choose(_owner, "选择协议工作区", recent, ForgetWorkspace) : recent.FirstOrDefault();
        if (path != null)
        {
            await LoadWorkspace(path, path == state?.Workspace ? state : null);
        }
    }

    private static LocalState? ReadLocalState()
    {
        try
        {
            return Read<LocalState>(LocalStatePath);
        }
        catch (JsonException)
        {
            // 本机状态损坏就当没有，下次关闭时会重写。
            return null;
        }
    }

    /// <summary>
    /// 只是不再记住这个工作区，不动磁盘上的目录。立即写盘，否则保存时的合并会把它加回来。
    /// </summary>
    private static void ForgetWorkspace(string path)
    {
        var state = ReadLocalState();
        if (state == null)
        {
            return;
        }

        state.Recent = RecentWorkspaces(state).Where(item => item != path).ToList();
        if (state.Workspace == path)
        {
            state.Workspace = string.Empty;
            state.OpenFiles = [];
            state.ActiveFile = string.Empty;
        }

        Write(LocalStatePath, state);
    }

    /// <summary>
    /// 用过且目录还在的工作区，上次打开的排最前。
    /// </summary>
    private static List<string> RecentWorkspaces(LocalState? state) =>
        (state?.Recent ?? []).Prepend(state?.Workspace ?? string.Empty).Where(Directory.Exists).Distinct().ToList();

    [RelayCommand]
    private async Task OpenWorkspace()
    {
        var path = await PickFolder("选择协议工作区（包含 Outer、Inner 的目录）");
        if (path != null)
        {
            await LoadWorkspace(path, null);
        }
    }

    private async Task LoadWorkspace(string path, LocalState? restore)
    {
        if (!await CloseAllTabs())
        {
            return;
        }

        SaveSettings();
        path = Path.GetFullPath(path);
        var missing = ScopeFolders.Where(folder => !Directory.Exists(Path.Combine(path, folder))).ToArray();
        if (missing.Length > 0)
        {
            var message = $"{path}\n\n缺少 {string.Join("、", missing)} 目录，是否在这里创建协议工作区？";
            if (await Dialogs.Ask(_owner, "初始化协议工作区", message, "创建", "取消") != 0)
            {
                return;
            }

            foreach (var folder in missing)
            {
                Directory.CreateDirectory(Path.Combine(path, folder));
            }
        }

        Workspace = path;
        if (!File.Exists(RoamingPath))
        {
            File.WriteAllText(RoamingPath, $"{RoamingHeader}\n[\n]\n");
        }

        Targets.Clear();
        try
        {
            foreach (var target in Read<WorkspaceSettings>(SettingsPath)?.Targets ?? [])
            {
                Targets.Add(target);
            }

            _settingsLoaded = true;
        }
        catch (JsonException e)
        {
            // 读不出来就不再回写，免得覆盖掉用户手写的配置。
            _settingsLoaded = false;
            Log($"✗ {SettingsFileName} 格式错误，本次不会保存导出设置：{e.Message}");
        }

        LoadRoaming();
        Refresh();
        Watch();
        foreach (var file in restore?.OpenFiles ?? [])
        {
            Open(file);
        }

        ActiveTab = Tabs.FirstOrDefault(tab => tab.Path == restore?.ActiveFile) ?? ActiveTab;
        SaveLocalState();
        Log($"已打开工作区 {path}");
    }

    private string SettingsPath => Path.Combine(Workspace, SettingsFileName);
    private string RoamingPath => Path.Combine(Workspace, RoamingFileName);

    private void SaveSettings()
    {
        if (HasWorkspace && _settingsLoaded)
        {
            Write(SettingsPath, new WorkspaceSettings { Targets = Targets.ToList() });
        }
    }

    private void SaveLocalState() => Write(LocalStatePath, new LocalState
    {
        Workspace = Workspace,
        // 重新读一次再合并：另一个实例可能刚写过，不能把它的工作区丢掉。
        Recent = RecentWorkspaces(ReadLocalState()).Prepend(Workspace).Where(Directory.Exists).Distinct().ToList(),
        OpenFiles = Tabs.Select(tab => tab.Path).ToList(),
        ActiveFile = ActiveTab?.Path ?? string.Empty
    });

    /// <summary>
    /// 窗口关闭前调用，返回 false 表示用户取消。
    /// </summary>
    public async Task<bool> ConfirmClose()
    {
        if (Tabs.Any(tab => tab.IsModified))
        {
            switch (await Dialogs.Ask(_owner, "有未保存的修改", "退出前是否保存所有修改？", "全部保存", "不保存", "取消"))
            {
                case 0: SaveAll(); break;
                case 1: break;
                default: return false;
            }
        }

        SaveSettings();
        SaveLocalState();
        return true;
    }

    #endregion

    #region 文件树

    [RelayCommand]
    private void Refresh()
    {
        Files.Clear();
        foreach (var folder in ScopeFolders.Select(folder => Path.Combine(Workspace, folder)).Where(Directory.Exists))
        {
            Files.Add(BuildNode(folder));
        }

        _treeSnapshot = ScanTree();
    }

    /// <summary>
    /// 文件树里会出现的所有路径，用来判断外部是否增删改名了文件，没变就不重建文件树。
    /// </summary>
    private string ScanTree() => string.Join('\n', ScopeFolders
        .Select(folder => Path.Combine(Workspace, folder))
        .Where(Directory.Exists)
        .SelectMany(folder => Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(folder, "*.proto", SearchOption.AllDirectories))
            .Prepend(folder))
        .Order(StringComparer.Ordinal));

    #endregion

    #region 外部修改

    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        try
        {
            var watcher = new FileSystemWatcher(Workspace)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            // 事件来自后台线程，转到界面线程再处理。
            void OnChanged(object sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(CheckExternalChanges);
            watcher.Changed += OnChanged;
            watcher.Created += OnChanged;
            watcher.Deleted += OnChanged;
            watcher.Renamed += OnChanged;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception e)
        {
            // 监听不了也不影响使用，窗口重新获得焦点时还会检查一次。
            Log($"✗ 无法监听工作区的文件变化：{e.Message}");
        }
    }

    /// <summary>
    /// 稍后检查工作区是否被外部修改。文件监听和窗口激活都会调用。
    /// </summary>
    public void CheckExternalChanges()
    {
        if (HasWorkspace)
        {
            _externalTimer.Stop();
            _externalTimer.Start();
        }
    }

    private async Task SyncExternalChanges()
    {
        if (_syncingExternal)
        {
            // 上一轮还在等用户回答对话框，结束后再查一遍。
            _externalPending = true;
            return;
        }

        _syncingExternal = true;
        try
        {
            if (ScanTree() != _treeSnapshot)
            {
                Refresh();
            }

            foreach (var tab in Tabs.ToList())
            {
                if (!File.Exists(tab.Path))
                {
                    if (tab.IsMissing)
                    {
                        continue;
                    }

                    tab.IsMissing = true;
                    Log($"{tab.Name} 已被外部删除");
                    if (await Dialogs.Ask(_owner, $"{tab.Name} 已被外部删除",
                            "磁盘上的文件已经不存在。保留标签页的话，保存时会重新创建这个文件。", "保留", "关闭标签页") == 0)
                    {
                        // 标成未保存，关闭或退出时会提醒，保存就能把文件写回去。
                        tab.IsModified = true;
                    }
                    else
                    {
                        var index = Tabs.IndexOf(tab);
                        Tabs.Remove(tab);
                        if (ActiveTab == tab)
                        {
                            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
                        }
                    }

                    continue;
                }

                tab.IsMissing = false;
                var text = tab.ReadExternalChange();
                if (text == null)
                {
                    continue;
                }

                var reload = !tab.IsModified || await Dialogs.Ask(_owner, $"{tab.Name} 已被外部修改",
                    "这个文件在编辑器里还有未保存的修改。是否丢弃这些修改，重新加载磁盘上的内容？", "重新加载", "保留我的修改") == 0;
                tab.AcceptExternalChange(text, reload);
                if (reload)
                {
                    Log($"{tab.Name} 被外部修改，已重新加载");
                }
            }

            if (!File.Exists(RoamingPath))
            {
                if (!_roamingMissing)
                {
                    _roamingMissing = true;
                    RoamingError = $"{RoamingFileName} 已被外部删除，点保存可以重新创建。";
                    Log($"✗ {RoamingFileName} 已被外部删除，在 RoamingType 面板点保存可以重新创建。");
                }
            }
            else if (File.ReadAllText(RoamingPath) != _roamingDiskText || _roamingMissing)
            {
                _roamingMissing = false;
                var reload = RoamingState() == _roamingSavedState || await Dialogs.Ask(_owner, $"{RoamingFileName} 已被外部修改",
                    "RoamingType 面板里还有未保存的修改。是否丢弃这些修改，重新加载磁盘上的内容？", "重新加载", "保留我的修改") == 0;
                if (reload)
                {
                    LoadRoaming();
                    Log($"{RoamingFileName} 被外部修改，已重新加载");
                }
                else
                {
                    // 记下这次的磁盘内容，同一次外部修改不再重复询问。
                    _roamingDiskText = File.ReadAllText(RoamingPath);
                }
            }

            // 没打开的文件变了也会影响重名、引用等检查结果。
            ValidateActive();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 文件可能正在被写入，写完还会再收到事件。
        }
        finally
        {
            _syncingExternal = false;
            if (_externalPending)
            {
                _externalPending = false;
                CheckExternalChanges();
            }
        }
    }

    private static FileNode BuildNode(string directory)
    {
        var node = new FileNode(directory, true);
        foreach (var child in Directory.GetDirectories(directory).Order())
        {
            node.Children.Add(BuildNode(child));
        }

        foreach (var file in Directory.GetFiles(directory, "*.proto").Order())
        {
            node.Children.Add(new FileNode(file, false));
        }

        return node;
    }

    private bool IsScopeRoot(FileNode node) => node.IsFolder && Path.GetDirectoryName(node.Path) == Workspace;

    partial void OnSelectedNodeChanged(FileNode? value)
    {
        if (value is { IsFolder: false })
        {
            Open(value.Path);
        }
    }

    [RelayCommand]
    private async Task NewFile(FileNode? node)
    {
        if (!HasWorkspace)
        {
            return;
        }

        var folder = node == null ? Path.Combine(Workspace, "Outer") : node.IsFolder ? node.Path : Path.GetDirectoryName(node.Path)!;
        var name = await Dialogs.Prompt(_owner, $"在 {Path.GetRelativePath(Workspace, folder)} 中新建协议文件", "NewProtocol.proto");
        if (name == null || !TryProtoPath(folder, name, out var path))
        {
            return;
        }

        File.WriteAllText(path, "// 所属 Scene，多个用逗号分隔，留空表示公共协议。\noption (NetworkProtocol) = \"\";\n\n");
        Refresh();
        Open(path);
    }

    [RelayCommand]
    private async Task Rename(FileNode node)
    {
        if (IsScopeRoot(node))
        {
            return;
        }

        var name = await Dialogs.Prompt(_owner, "重命名", node.Name);
        var folder = Path.GetDirectoryName(node.Path)!;
        if (name == null || name == node.Name)
        {
            return;
        }

        string path;
        if (node.IsFolder)
        {
            path = Path.Combine(folder, name);
            if (!IsValidName(name) || Exists(path))
            {
                return;
            }

            Directory.Move(node.Path, path);
        }
        else
        {
            if (!TryProtoPath(folder, name, out path))
            {
                return;
            }

            File.Move(node.Path, path);
        }

        foreach (var tab in Tabs.Where(tab => IsSameOrInside(tab.Path, node.Path)))
        {
            tab.Path = path + tab.Path[node.Path.Length..];
        }

        Refresh();
    }

    [RelayCommand]
    private async Task Delete(FileNode node)
    {
        if (IsScopeRoot(node))
        {
            return;
        }

        var what = node.IsFolder ? "文件夹及其中所有协议文件" : "协议文件";
        if (await Dialogs.Ask(_owner, $"删除 {node.Name}", $"将永久删除该{what}，无法恢复。", "删除", "取消") != 0)
        {
            return;
        }

        foreach (var tab in Tabs.Where(tab => IsSameOrInside(tab.Path, node.Path)).ToList())
        {
            Tabs.Remove(tab);
        }

        if (node.IsFolder)
        {
            Directory.Delete(node.Path, true);
        }
        else
        {
            File.Delete(node.Path);
        }

        ActiveTab ??= Tabs.LastOrDefault();
        Refresh();
    }

    [RelayCommand]
    private async Task Reveal(FileNode? node)
    {
        var path = node?.Path ?? Workspace;
        var directory = node is { IsFolder: false } ? Path.GetDirectoryName(path)! : path;
        await _owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory));
    }

    private bool TryProtoPath(string folder, string name, out string path)
    {
        if (!name.EndsWith(".proto", StringComparison.OrdinalIgnoreCase))
        {
            name += ".proto";
        }

        path = Path.Combine(folder, name);
        return IsValidName(name) && !Exists(path);
    }

    private bool IsValidName(string name)
    {
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim('.').Length > 0)
        {
            return true;
        }

        Log($"✗ 无效的名称：{name}");
        return false;
    }

    private bool Exists(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return false;
        }

        Log($"✗ 已存在：{path}");
        return true;
    }

    private static bool IsSameOrInside(string path, string root) =>
        path == root || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    #endregion

    #region 标签页

    public void Open(string path)
    {
        var tab = Tabs.FirstOrDefault(tab => tab.Path == path);
        if (tab == null)
        {
            if (!File.Exists(path))
            {
                return;
            }

            tab = new EditorTab(path);
            tab.Document.TextChanged += (_, _) => { _validateTimer.Stop(); _validateTimer.Start(); };
            Tabs.Add(tab);
        }

        ActiveTab = tab;
    }

    partial void OnActiveTabChanged(EditorTab? value) => ValidateActive();

    [RelayCommand]
    private void Save()
    {
        ActiveTab?.Save();
        ValidateActive();
    }

    private void SaveAll()
    {
        foreach (var tab in Tabs.Where(tab => tab.IsModified))
        {
            tab.Save();
        }
    }

    [RelayCommand]
    private async Task CloseTab(EditorTab? tab)
    {
        tab ??= ActiveTab;
        if (tab == null || !await ConfirmDiscard(tab))
        {
            return;
        }

        var index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if (ActiveTab == tab)
        {
            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
        }
    }

    private async Task<bool> CloseAllTabs()
    {
        foreach (var tab in Tabs.ToList())
        {
            if (!await ConfirmDiscard(tab))
            {
                return false;
            }
        }

        Tabs.Clear();
        ActiveTab = null;
        return true;
    }

    private async Task<bool> ConfirmDiscard(EditorTab tab)
    {
        if (!tab.IsModified)
        {
            return true;
        }

        switch (await Dialogs.Ask(_owner, $"保存 {tab.Name}？", "文件有未保存的修改。", "保存", "不保存", "取消"))
        {
            case 0: tab.Save(); return true;
            case 1: return true;
            default: return false;
        }
    }

    private void ValidateActive()
    {
        Problems.Clear();
        if (ActiveTab != null)
        {
            ActiveTab.Diagnostics = ProtocolService.Validate(Workspace, ActiveTab.Path, ActiveTab.Document.Text,
                RoamingTypes.Select(entry => entry.Name).ToHashSet(), out var names);
            // 正在输入导致暂时解析失败时沿用上一次的结果，避免引用颜色一闪一闪。
            MessageNames = names ?? MessageNames;
            foreach (var diagnostic in ActiveTab.Diagnostics)
            {
                Problems.Add(diagnostic);
            }
        }

        DiagnosticsChanged?.Invoke();
    }

    #endregion

    #region 导出

    [RelayCommand]
    private void AddTarget() => Targets.Add(new ExportTarget { Language = Languages.FirstOrDefault() ?? "cs" });

    [RelayCommand]
    private void RemoveTarget(ExportTarget target) => Targets.Remove(target);

    [RelayCommand]
    private async Task BrowseTarget(ExportTarget target)
    {
        var path = await PickFolder("选择输出目录");
        if (path != null)
        {
            target.Directory = Path.GetRelativePath(Workspace, path);
        }
    }

    [RelayCommand]
    private async Task Export()
    {
        if (!HasWorkspace || IsExporting)
        {
            return;
        }

        if (Targets.Count == 0)
        {
            ShowExport = true;
            Log("✗ 还没有输出目标，请先在「导出」页添加。");
            return;
        }

        SaveAll();
        SaveSettings();
        ValidateActive();
        IsExporting = true;
        BottomTab = 1;
        Log("开始导出…");
        try
        {
            var requests = Targets.Select(t => new ExportRequest(t.IsServer, t.Language, t.Directory)).ToList();
            var (success, log) = await ProtocolService.ExportAsync(Workspace, requests);
            Log(log);
            Log(success ? "✓ 导出完成" : "✗ 导出失败");
        }
        catch (Exception e)
        {
            Log($"✗ 导出失败：{e.Message}");
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private void ClearOutput() => Output = string.Empty;

    private void Log(string text) => Output += $"[{DateTime.Now:HH:mm:ss}] {text}\n";

    #endregion

    #region RoamingType

    private void LoadRoaming()
    {
        RoamingTypes.Clear();
        RoamingError = string.Empty;
        try
        {
            _roamingDiskText = File.ReadAllText(RoamingPath);
            var configs = JsonSerializer.Deserialize<List<RoamingTypeConfig>>(_roamingDiskText, Json) ?? [];
            foreach (var config in configs)
            {
                RoamingTypes.Add(new RoamingEntry { Name = config.Name, Value = config.Value });
            }
        }
        catch (Exception e)
        {
            RoamingError = $"{RoamingFileName} 读取失败：{e.Message}";
        }

        _roamingSavedState = RoamingState();
        ValidateActive();
    }

    private string RoamingState() => string.Join('\n', RoamingTypes.Select(entry => $"{entry.Name}={entry.Value}"));

    [RelayCommand]
    private void AddRoaming() => RoamingTypes.Add(new RoamingEntry
    {
        Name = "NewRoamingType",
        Value = Math.Max(10000, RoamingTypes.Select(entry => entry.Value).DefaultIfEmpty().Max()) + 1
    });

    [RelayCommand]
    private void RemoveRoaming(RoamingEntry entry) => RoamingTypes.Remove(entry);

    [RelayCommand]
    private void ReloadRoaming() => LoadRoaming();

    [RelayCommand]
    private void SaveRoaming()
    {
        // 与导出工具读取 RoamingType.conf 时的检查保持一致，避免保存出导不出去的配置。
        var names = new HashSet<string>();
        foreach (var entry in RoamingTypes)
        {
            RoamingError = string.IsNullOrWhiteSpace(entry.Name) ? "名称不能为空"
                : entry.Name.Any(c => !char.IsLetterOrDigit(c) && c != '_') || char.IsDigit(entry.Name[0]) ? $"「{entry.Name}」不是合法的标识符"
                : !names.Add(entry.Name) ? $"名称「{entry.Name}」重复"
                : entry.Value <= 10000 ? $"「{entry.Name}」的 value 必须大于 10000"
                : string.Empty;
            if (RoamingError.Length > 0)
            {
                return;
            }
        }

        var lines = RoamingTypes.Select(entry => $"  {{ \"name\": \"{entry.Name}\", \"value\": {entry.Value} }}");
        _roamingDiskText = $"{RoamingHeader}\n[\n{string.Join(",\n", lines)}\n]\n";
        _roamingSavedState = RoamingState();
        File.WriteAllText(RoamingPath, _roamingDiskText);
        _roamingMissing = false;
        RoamingError = string.Empty;
        Log($"已保存 {RoamingFileName}");
        ValidateActive();
    }

    #endregion

    private async Task<string?> PickFolder(string title)
    {
        var start = HasWorkspace ? await _owner.StorageProvider.TryGetFolderFromPathAsync(Workspace) : null;
        var folders = await _owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = start });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private static T? Read<T>(string path) where T : class =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    }
}
