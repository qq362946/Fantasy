#!/bin/bash
# Fantasy Protocol Editor 打包脚本
#   ./build-app.sh            打包全部平台
#   ./build-app.sh osx-arm64  只打包指定平台（osx-arm64 / osx-x64 / win-x64 / win-arm64 / linux-x64）
# 每个平台打包完会在 bin/Release/app 下生成一个 zip，文件名带版本号，可以直接发给别人。
# 产物依赖系统的 .NET 运行时（framework-dependent），包小，但目标机器需要先安装 .NET 运行时：
#   https://dotnet.microsoft.com/download/dotnet

set -euo pipefail

EXECUTABLE="Fantasy-Next.ProtocolEditor"
BUNDLE_ID="com.fantasy.protocoleditor"
PROJECT_DIR="$(cd "$(dirname "$0")" && pwd)"
# 产品名在 ProtocolEditor.csproj 的 <Product>，版本号在 Tools/Directory.Build.props 的 <Version>。
APP_NAME="$(dotnet msbuild "$PROJECT_DIR/ProtocolEditor.csproj" -getProperty:Product)"
VERSION="$(dotnet msbuild "$PROJECT_DIR/ProtocolEditor.csproj" -getProperty:Version)"
OUT_DIR="$PROJECT_DIR/bin/Release/app"
if [ $# -gt 0 ]; then RIDS=("$@"); else RIDS=(osx-arm64 osx-x64 win-x64 win-arm64); fi

publish() # <rid> <输出目录>
{
    dotnet publish "$PROJECT_DIR/ProtocolEditor.csproj" -c Release -r "$1" --self-contained false -o "$2" --nologo -v quiet
    # 调试符号用户用不上；SkiaSharp 的 Windows 原生库还自带 100MB 左右的 .pdb
    find "$2" -name "*.pdb" -delete
}

package_zip() # <要压缩的 .app 或目录> <rid>
{
    local zip="$OUT_DIR/${APP_NAME// /-}-$VERSION-$2.zip"
    rm -f "$zip"
    if command -v ditto > /dev/null; then
        # macOS 自带；Apple 推荐用它压缩 .app，能保留权限、符号链接和签名
        ditto -c -k --sequesterRsrc --keepParent "$1" "$zip"
    elif command -v zip > /dev/null; then
        (cd "$(dirname "$1")" && zip -qry "$zip" "$(basename "$1")")
    elif command -v powershell.exe > /dev/null; then
        # Windows 的 Git Bash 没有 zip 命令
        powershell.exe -NoProfile -Command "Compress-Archive -Force -Path '$(cygpath -w "$1")' -DestinationPath '$(cygpath -w "$zip")'"
    else
        echo "  (没有找到 zip、ditto 或 PowerShell，跳过压缩)"
        return
    fi
    echo "  → $zip ($(du -h "$zip" | cut -f1))"
}

build_mac() # <rid>
{
    local app="$OUT_DIR/$APP_NAME ($1).app"
    rm -rf "$app"
    # 模板按 AppContext.BaseDirectory 查找，和可执行文件一起放在 Contents/MacOS 即可。
    publish "$1" "$app/Contents/MacOS"
    mkdir -p "$app/Contents/Resources"
    cp "$PROJECT_DIR/Assets/app-icon.icns" "$app/Contents/Resources/"

    cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>$APP_NAME</string>
    <key>CFBundleDisplayName</key><string>$APP_NAME</string>
    <key>CFBundleExecutable</key><string>$EXECUTABLE</string>
    <key>CFBundleIdentifier</key><string>$BUNDLE_ID</string>
    <key>CFBundleIconFile</key><string>app-icon.icns</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    <key>CFBundleShortVersionString</key><string>$VERSION</string>
    <key>CFBundleVersion</key><string>$VERSION</string>
    <key>LSMinimumSystemVersion</key><string>12.0</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
EOF

    chmod +x "$app/Contents/MacOS/$EXECUTABLE"

    # Apple Silicon 不允许运行未签名的程序；在 macOS 上打包时做一次本机临时签名。
    if command -v codesign > /dev/null; then
        codesign --force --deep --sign - "$app"
    else
        echo "  (不在 macOS 上，跳过签名：拷到 Mac 后执行 codesign --force --deep --sign - \"$(basename "$app")\")"
    fi

    echo "✓ $app"
    package_zip "$app" "$1"
}

build_folder() # <rid>
{
    local dir="$OUT_DIR/$APP_NAME ($1)"
    rm -rf "$dir"
    publish "$1" "$dir"
    echo "✓ $dir"
    package_zip "$dir" "$1"
}

mkdir -p "$OUT_DIR"

# 清理旧版本（或旧产品名）的 zip。当前版本其他平台的 zip 保留，只打一个平台时不会把它们删掉。
find "$OUT_DIR" -maxdepth 1 -name "*.zip" ! -name "${APP_NAME// /-}-$VERSION-*.zip" -print -delete | sed 's#^#  已删除旧包：#'
# 改过产品名时，旧名字的 .app 和程序目录也一起清理。
find "$OUT_DIR" -mindepth 1 -maxdepth 1 -type d ! -name "$APP_NAME (*)" ! -name "$APP_NAME (*).app" -print -exec rm -rf {} + | sed 's#^#  已删除旧目录：#'

for rid in "${RIDS[@]}"; do
    echo "==> $rid"
    case "$rid" in
        osx-*) build_mac "$rid" ;;
        *)     build_folder "$rid" ;;
    esac
done

echo ""
# 从工程读出需要的 .NET 版本，提示给使用者
DOTNET_VERSION="$(dotnet msbuild "$PROJECT_DIR/ProtocolEditor.csproj" -getProperty:TargetFramework | sed 's/^net//')"

echo "完成，产物在：$OUT_DIR"
echo "运行前需要安装 .NET $DOTNET_VERSION 运行时（选 .NET Runtime 即可，SDK 或 Desktop Runtime 也包含它）：https://dotnet.microsoft.com/download/dotnet/$DOTNET_VERSION"
echo "macOS：拷到 /Applications 后双击即可。从网上下载的包首次打开被拦截时，执行："
echo "  xattr -dr com.apple.quarantine \"/Applications/$APP_NAME (osx-arm64).app\""
