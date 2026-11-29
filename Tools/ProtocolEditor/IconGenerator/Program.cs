using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using SkiaSharp;
using Svg.Skia;

// 默认读写本工程旁边的 Assets 目录，也可以传入别的目录：dotnet run --project IconGenerator -- <Assets 目录>
var assets = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetFullPath(Path.Combine(SourceDirectory(), "..", "Assets"));
var source = Path.Combine(assets, "app-icon.svg");

var svg = new SKSvg();
if (svg.Load(source) is not { } picture)
{
    Console.Error.WriteLine($"无法读取 {source}");
    return 1;
}

// 每个尺寸单独渲染，小图比缩放大图清晰。
var cache = new Dictionary<int, byte[]>();
byte[] Png(int size)
{
    if (cache.TryGetValue(size, out var data))
    {
        return data;
    }

    using var bitmap = new SKBitmap(size, size);
    using (var canvas = new SKCanvas(bitmap))
    {
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(size / picture.CullRect.Width);
        canvas.DrawPicture(picture);
    }

    using var image = SKImage.FromBitmap(bitmap);
    return cache[size] = image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
}

// 程序内（窗口、关于、欢迎页、Dock）
File.WriteAllBytes(Path.Combine(assets, "app-icon.png"), Png(512));

// Windows exe：ICO 里直接存 PNG（Vista 起支持）
int[] icoSizes = [16, 24, 32, 48, 64, 256];
using (var ico = new BinaryWriter(File.Create(Path.Combine(assets, "app-icon.ico"))))
{
    ico.Write((ushort)0);
    ico.Write((ushort)1);
    ico.Write((ushort)icoSizes.Length);
    var offset = 6 + 16 * icoSizes.Length;
    foreach (var size in icoSizes)
    {
        ico.Write((byte)(size % 256)); // 256 记作 0
        ico.Write((byte)(size % 256));
        ico.Write((byte)0);
        ico.Write((byte)0);
        ico.Write((ushort)1);
        ico.Write((ushort)32);
        ico.Write(Png(size).Length);
        ico.Write(offset);
        offset += Png(size).Length;
    }

    foreach (var size in icoSizes)
    {
        ico.Write(Png(size));
    }
}

// macOS .app：ICNS，类型码对应的像素尺寸见 Apple 的 icns 格式
(string Type, int Size)[] icnsEntries =
[
    ("icp4", 16), ("icp5", 32), ("ic11", 32), ("ic12", 64), ("ic07", 128),
    ("ic13", 256), ("ic08", 256), ("ic14", 512), ("ic09", 512), ("ic10", 1024)
];
using (var icns = new MemoryStream())
{
    void Chunk(string type, byte[] data)
    {
        icns.Write(System.Text.Encoding.ASCII.GetBytes(type));
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length + 8);
        icns.Write(length);
        icns.Write(data);
    }

    foreach (var (type, size) in icnsEntries)
    {
        Chunk(type, Png(size));
    }

    var body = icns.ToArray();
    icns.SetLength(0);
    Chunk("icns", body);
    File.WriteAllBytes(Path.Combine(assets, "app-icon.icns"), icns.ToArray());
}

Console.WriteLine($"已由 {source} 生成 app-icon.png / app-icon.ico / app-icon.icns");
return 0;

static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
