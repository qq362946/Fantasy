using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Fantasy.ProtocolEditor.Views;

/// <summary>
/// 简单的模态对话框。按钮 0 是主按钮，Enter 选它，Esc 或关窗返回 -1。
/// </summary>
public static class Dialogs
{
    public static async Task<int> Ask(Window owner, string title, Control body, params string[] buttons)
    {
        var result = -1;
        var window = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 400,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = owner.Icon
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i], MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (i == 0)
            {
                button.Classes.Add("accent");
            }

            button.Click += (_, _) => { result = index; window.Close(); };
            row.Children.Add(button);
        }

        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { result = 0; window.Close(); }
            else if (e.Key == Key.Escape) { window.Close(); }
        };

        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 20),
            Spacing = 20,
            Children = { new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold }, body, row }
        };

        await window.ShowDialog(owner);
        return result;
    }

    public static Task<int> Ask(Window owner, string title, string message, params string[] buttons) =>
        Ask(owner, title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Opacity = 0.8 }, buttons);

    public static Task<int> About(Window owner)
    {
        var body = new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://Fantasy-Next.ProtocolEditor/Assets/app-icon.png"))), Width = 88, Height = 88, Margin = new Thickness(0, 0, 0, 8) },
                new TextBlock { Text = App.ProductName, FontSize = 20, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = $"版本 {App.Version}", HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.8 },
                new TextBlock { Text = "Fantasy 框架的网络协议编辑与导出工具", HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.6, Margin = new Thickness(0, 8, 0, 0) },
                new TextBlock { Text = $".NET {Environment.Version} · Avalonia {typeof(Application).Assembly.GetName().Version?.ToString(3)}", HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.45, FontSize = 12 }
            }
        };

        return Ask(owner, $"关于 {App.ProductName}", body, "确定");
    }

    /// <summary>
    /// 从列表里选一项，双击等同于主按钮。remove 在用户把某项移出列表时调用。
    /// </summary>
    public static async Task<string?> Choose(Window owner, string title, IEnumerable<string> items, Action<string> remove)
    {
        var source = new ObservableCollection<string>(items);
        var list = new ListBox { ItemsSource = source, SelectedIndex = 0, MaxHeight = 320 };
        list.AttachedToVisualTree += (_, _) => list.Focus();

        var picked = false;
        list.DoubleTapped += (_, _) =>
        {
            if (list.SelectedItem != null)
            {
                picked = true;
                (TopLevel.GetTopLevel(list) as Window)?.Close();
            }
        };

        var removeButton = new Button { Content = "从列表移除", HorizontalAlignment = HorizontalAlignment.Left };
        removeButton.Click += (_, _) =>
        {
            if (list.SelectedItem is string item)
            {
                source.Remove(item);
                remove(item);
                list.SelectedIndex = 0;
                list.Focus();
            }
        };

        var body = new StackPanel { Spacing = 8, Children = { list, removeButton } };
        return await Ask(owner, title, body, "打开", "取消") == 0 || picked ? list.SelectedItem as string : null;
    }

    public static async Task<string?> Prompt(Window owner, string title, string text)
    {
        var box = new TextBox { Text = text, MinWidth = 360 };
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
        return await Ask(owner, title, box, "确定", "取消") == 0 && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }
}
