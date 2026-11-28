#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../src/DaiCoop"

game_dir="${DAISEN_GAME_DIR:-$HOME/Data/SteamLibrary/steamapps/common/Daisen}"
if [[ ! -d "$game_dir/BepInEx/plugins" ]]; then
    game_dir="$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/common/Daisen"
fi
if [[ ! -d "$game_dir/BepInEx/plugins" ]]; then
    echo "Daisen BepInEx plugins directory not found. Set DAISEN_GAME_DIR." >&2
    exit 1
fi

dotnet build -p:GameDir="$game_dir/"
install -m 644 bin/Debug/net8.0/DaiCoop.dll "$game_dir/BepInEx/plugins/DaiCoop.dll"
