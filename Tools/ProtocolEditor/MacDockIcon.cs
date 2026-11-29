using System.Runtime.InteropServices;

namespace Fantasy.ProtocolEditor;

/// <summary>
/// 用 dotnet run 或 IDE 启动时没有 .app 包，macOS 读不到 Info.plist 里的图标，Dock 会显示默认图标。
/// Avalonia 不会把 Window.Icon 设成 Dock 图标，这里直接调用 NSApplication.setApplicationIconImage:。
/// </summary>
internal static class MacDockIcon
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, byte[] bytes, nuint length);

    public static void Set(Stream png)
    {
        try
        {
            using var buffer = new MemoryStream();
            png.CopyTo(buffer);
            var bytes = buffer.ToArray();

            var data = Send(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), bytes, (nuint)bytes.Length);
            var image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")), sel_registerName("initWithData:"), data);
            var app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            Send(app, sel_registerName("setApplicationIconImage:"), image);
        }
        catch (Exception e)
        {
            // 只影响 Dock 图标，失败了不能让程序起不来。
            Console.Error.WriteLine($"设置 Dock 图标失败：{e.Message}");
        }
    }
}
