#!/bin/bash
# ProtocolExport 命令行工具打包脚本
#   ./build-app.sh            打包全部平台
#   ./build-app.sh linux-x64  只打包指定平台（osx-arm64 / osx-x64 / win-x64 / win-arm64 / linux-x64 / linux-arm64）
# 每个平台输出到 ProtocolExport/bin/Release/app 下的一个目录，并生成带版本号的 zip。
# 产物依赖系统的 .NET 运行时（framework-dependent），目标机器需要先安装 .NET 运行时。

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT="$SCRIPT_DIR/ProtocolExport/ProtocolExport.csproj"
OUT_DIR="$SCRIPT_DIR/ProtocolExport/bin/Release/app"
# 版本号在 Tools/Directory.Build.props 的 <Version>，和 ProtocolEditor 共用。
NAME="$(dotnet msbuild "$PROJECT" -getProperty:AssemblyName)"
VERSION="$(dotnet msbuild "$PROJECT" -getProperty:Version)"
DOTNET_VERSION="$(dotnet msbuild "$PROJECT" -getProperty:TargetFramework | sed 's/^net//')"
if [ $# -gt 0 ]; then RIDS=("$@"); else RIDS=(osx-arm64 osx-x64 win-x64 win-arm64 linux-x64); fi

package_zip() # <要压缩的目录> <rid>
{
    local zip="$OUT_DIR/$NAME-$VERSION-$2.zip"
    rm -f "$zip"
    if command -v ditto > /dev/null; then
        # macOS 自带，能保留权限和签名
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

build() # <rid>
{
    local dir="$OUT_DIR/$NAME ($1)"
    rm -rf "$dir"
    # 模板按 AppContext.BaseDirectory 查找，publish 会把 Templates 目录放在可执行文件旁边。
    # 命令行帮助只保留英文和简体中文，和编辑器一致；值里有分号，要带引号传给 MSBuild
    dotnet publish "$PROJECT" -c Release -r "$1" --self-contained false -o "$dir" --nologo -v quiet \
        '-p:SatelliteResourceLanguages="en;zh-Hans"'
    find "$dir" -name "*.pdb" -delete

    # Apple Silicon 不允许运行未签名的程序；在 macOS 上打包时做一次本机临时签名。
    if [[ "$1" == osx-* ]]; then
        if command -v codesign > /dev/null; then
            codesign --force --sign - "$dir/$NAME"
        else
            echo "  (不在 macOS 上，跳过签名：拷到 Mac 后执行 codesign --force --sign - $NAME)"
        fi
    fi

    echo "✓ $dir"
    package_zip "$dir" "$1"
}

mkdir -p "$OUT_DIR"
# 清理旧版本的 zip 和名字对不上的目录；当前版本其他平台的产物保留。
find "$OUT_DIR" -maxdepth 1 -name "*.zip" ! -name "$NAME-$VERSION-*.zip" -print -delete | sed 's#^#  已删除旧包：#'
find "$OUT_DIR" -mindepth 1 -maxdepth 1 -type d ! -name "$NAME (*)" -print -exec rm -rf {} + | sed 's#^#  已删除旧目录：#'

for rid in "${RIDS[@]}"; do
    echo "==> $rid"
    build "$rid"
done

echo ""
echo "完成，产物在：$OUT_DIR"
echo "运行前需要安装 .NET $DOTNET_VERSION 运行时：https://dotnet.microsoft.com/download/dotnet/$DOTNET_VERSION"
echo "用法：$NAME -p <协议目录> -o c:cs=<客户端输出目录> -o s:cs=<服务端输出目录>"
echo "macOS 上从网上下载的包被拦截时，在解压后的目录里执行：xattr -dr com.apple.quarantine ."
