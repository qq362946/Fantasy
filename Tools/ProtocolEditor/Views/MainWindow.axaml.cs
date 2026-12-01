using System.ComponentModel;
using System.Windows.Input;
using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Rendering;
using Fantasy.ProtocolEditor.Services;
using Fantasy.ProtocolEditor.ViewModels;

namespace Fantasy.ProtocolEditor.Views;

/// <summary>
/// 只负责 AvaloniaEdit 相关的部分：切换文档、补全、错误波浪线、快捷键。其余逻辑都在 ViewModel。
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly ErrorMarkers _markers = new();
    private CompletionWindow? _completion;
    private EditorTab? _shownTab;
    private bool _closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm = new MainWindowViewModel(this);

        using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Fantasy.ProtocolEditor.Resources.Protobuf.xshd")!)
        using (var reader = XmlReader.Create(stream))
        {
            Editor.SyntaxHighlighting = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        }

        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.TextArea.TextView.Margin = new Thickness(12, 0, 0, 0);
        Editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.Parse("#26282E"));
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_markers);
        // 放在语法高亮之后，才能覆盖它给注释上的灰色。
        Editor.TextArea.TextView.LineTransformers.Add(new ReferenceColorizer(name => _vm.MessageNames.Contains(name), _vm.IsRoamingType));
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaretText();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.DiagnosticsChanged += ApplyMarkers;
        ProblemList.DoubleTapped += (_, _) => GoTo(ProblemList.SelectedItem as Diagnostic);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        Opened += async (_, _) => await _vm.InitializeAsync();
        // 文件监听偶尔会漏事件，切回窗口时再检查一次外部修改。
        Activated += (_, _) => _vm.CheckExternalChanges();
        UpdateTitle();
    }

    private void UpdateTitle() => Title = _vm.HasWorkspace
        ? $"{_vm.WorkspaceName} — {App.ProductName} {App.Version}"
        : $"{App.ProductName} {App.Version}";

    private async void OnAboutClick(object? sender, RoutedEventArgs e) => await Dialogs.About(this);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.ActiveTab):
                ShowTab(_vm.ActiveTab);
                break;
            case nameof(MainWindowViewModel.Workspace):
                UpdateTitle();
                break;
            case nameof(MainWindowViewModel.Output):
                OutputBox.CaretIndex = _vm.Output.Length;
                break;
        }
    }

    private void ShowTab(EditorTab? tab)
    {
        if (_shownTab != null)
        {
            _shownTab.CaretOffset = Editor.CaretOffset;
        }

        _shownTab = tab;
        Editor.Document = tab?.Document ?? new TextDocument();
        Editor.CaretOffset = Math.Min(tab?.CaretOffset ?? 0, Editor.Document.TextLength);
        // 布局完成后再滚动，否则视口高度还是 0，会滚过头。
        Dispatcher.UIThread.Post(() => Editor.TextArea.Caret.BringCaretToView(), DispatcherPriority.Loaded);
        ApplyMarkers();
        UpdateCaretText();
    }

    private void ApplyMarkers()
    {
        _markers.Set(Editor.Document, _vm.Problems.Select(problem => problem.Line));
        Editor.TextArea.TextView.Redraw();
    }

    private void UpdateCaretText() =>
        _vm.CaretText = $"行 {Editor.TextArea.Caret.Line}，列 {Editor.TextArea.Caret.Column}";

    private void GoTo(Diagnostic? diagnostic)
    {
        if (diagnostic is not { Line: > 0 } || diagnostic.Line > Editor.Document.LineCount)
        {
            return;
        }

        Editor.TextArea.Caret.Location = new TextLocation(diagnostic.Line, 1);
        Editor.ScrollToLine(diagnostic.Line);
        Editor.TextArea.Focus();
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        var prefix = _completion == null ? InterfaceCompletion.PrefixAt(Editor.Document, Editor.CaretOffset) : null;
        var items = InterfaceCompletion.All.Where(item => prefix != null && item.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        if (items.Count == 0)
        {
            return;
        }

        _completion = new CompletionWindow(Editor.TextArea) { StartOffset = Editor.CaretOffset - prefix!.Length, MinWidth = 260 };
        foreach (var item in items)
        {
            _completion.CompletionList.CompletionData.Add(item);
        }

        _completion.Closed += (_, _) => _completion = null;
        _completion.Show();
    }

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        // Windows/Linux 用 Ctrl，macOS 用 Cmd。
        var command = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        ICommand? action = e.Key switch
        {
            Key.F5 when e.KeyModifiers == KeyModifiers.None => _vm.ExportCommand,
            Key.S when command => _vm.SaveCommand,
            Key.O when command => _vm.OpenWorkspaceCommand,
            Key.N when command => _vm.NewFileCommand,
            Key.W when command => _vm.CloseTabCommand,
            _ => null
        };

        if (action != null)
        {
            action.Execute(null);
            e.Handled = true;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed)
        {
            return;
        }

        e.Cancel = true;
        if (await _vm.ConfirmClose())
        {
            _closeConfirmed = true;
            Close();
        }
    }
}
