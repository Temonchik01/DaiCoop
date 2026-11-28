#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
game_dir="${DAISEN_GAME_DIR:-$HOME/Data/SteamLibrary/steamapps/common/Daisen}"
if [[ ! -d "$game_dir/BepInEx/core" || ! -d "$game_dir/BepInEx/interop" ]]; then
    game_dir="$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/common/Daisen"
fi
if [[ ! -d "$game_dir/BepInEx/core" || ! -d "$game_dir/BepInEx/interop" ]]; then
    echo "Daisen BepInEx/core and BepInEx/interop not found. Set DAISEN_GAME_DIR." >&2
    exit 1
fi

out_zip="$repo_root/daisen-bepinex-deps.zip"
rm -f "$out_zip"
(
    cd "$game_dir"
    zip -qr "$out_zip" BepInEx/core/*.dll BepInEx/interop/*.dll
)
echo "Created $out_zip ($(du -h "$out_zip" | cut -f1))"
echo "Upload this file to a GitHub pre-release tagged 'ci-deps' (or set its download URL in secret BEPINEX_DEPS_URL)."
