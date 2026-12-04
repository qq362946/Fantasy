#!/bin/bash
# 编译 Fantasy-Next.Unity.Entitas.SourceGenerator，并把 DLL 更新到 ../RoslynAnalyzers/。
#   ./build.sh
# 在任何目录下运行都可以。改完生成器源码后运行一次，再回到 Unity，它会自动重新编译脚本。

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT="$SCRIPT_DIR/Fantasy-Next.Unity.Entitas.SourceGenerator.csproj"
BUILT="$SCRIPT_DIR/bin/Release/netstandard2.0/Fantasy-Next.Unity.Entitas.SourceGenerator.dll"
TARGET="$(cd "$SCRIPT_DIR/../RoslynAnalyzers" && pwd)/Fantasy-Next.Unity.Entitas.SourceGenerator.dll"

# Release 编译结束时，csproj 里的 CopyToRoslynAnalyzers 会把 DLL 拷到 RoslynAnalyzers。
dotnet build "$PROJECT" -c Release --nologo -v quiet

# 确认拷过去的就是这次编译出来的那个。
if ! cmp -s "$BUILT" "$TARGET"; then
    echo "失败：$TARGET 没有更新，和编译结果不一样" >&2
    exit 1
fi

echo "已更新 $TARGET"
