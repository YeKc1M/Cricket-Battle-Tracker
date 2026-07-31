#!/usr/bin/env bash
# 编译并把 Mod 部署到游戏根目录的 Mod/ququ-data/ 下
# 注意：部署前请先关闭游戏（游戏运行时会占用 dll 文件）
set -euo pipefail
cd "$(dirname "$0")"

dotnet build -c Release
dotnet build -c Release frontend/ququ-data-frontend.csproj

MOD_DIR="../Mod/ququ-data" # 代码文件在太吾绘卷游戏根目录下
mkdir -p "$MOD_DIR/Plugins"
cp Config.lua "$MOD_DIR/Config.lua"
cp bin/Release/net8.0/QuquDataBackend.dll "$MOD_DIR/Plugins/QuquDataBackend.dll"
cp frontend/bin/Release/netstandard2.1/QuquDataFrontend.dll "$MOD_DIR/Plugins/QuquDataFrontend.dll"

echo "Deployed to $MOD_DIR"
