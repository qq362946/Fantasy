using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Fantasy.ProtocolEditor.Views;

namespace Fantasy.ProtocolEditor;

public sealed class App : Application
{
    /// <summary>
    /// 来自 ProtocolEditor.csproj 的 &lt;Product&gt;。
    /// </summary>
    public static string ProductName { get; } = typeof(App).Assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;

    /// <summary>
    /// 来自 Tools/Directory.Build.props 的 &lt;Version&gt;，和 ProtocolExport 共用。
    /// </summary>
    public static string Version { get; } =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Name = ProductName;

        // 替换 macOS 应用菜单里默认的「About Avalonia」。
        var about = new NativeMenuItem($"关于 {ProductName}");
        about.Click += OnAboutClick;
        NativeMenu.SetMenu(this, new NativeMenu { about });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
            if (OperatingSystem.IsMacOS())
            {
                MacDockIcon.Set(AssetLoader.Open(new Uri("avares://Fantasy-Next.ProtocolEditor/Assets/app-icon.png")));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async void OnAboutClick(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
        {
            await Dialogs.About(owner);
        }
    }
}
