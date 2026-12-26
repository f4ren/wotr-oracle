#!/usr/bin/env bash
# Builds the mod, backs up the Mods folder and UMM settings, installs into the game (macOS, Linux/Proton).
# Set GameDir if the game is not in Steam's default folder.
set -e
cd "$(dirname "$0")"
if [ "$(uname)" = "Darwin" ]; then
  DEFAULT="$HOME/Library/Application Support/Steam/steamapps/common/Pathfinder Second Adventure/Wrath.app"
  DATA="Contents/Resources/Data"
else
  DEFAULT="$HOME/.local/share/Steam/steamapps/common/Pathfinder Second Adventure"
  DATA="Wrath_Data"
fi
export GameDir="${GameDir:-$DEFAULT}"
[ -d "$GameDir/$DATA/Managed" ] || { echo "Game not found in '$GameDir'. Set GameDir."; exit 1; }

dotnet build mod -c Release -v quiet --nologo
BACKUP="backups/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$BACKUP"
[ -d "$GameDir/Mods" ] && cp -Rp "$GameDir/Mods" "$BACKUP/Mods"
cp -p "$GameDir/$DATA/Managed/UnityModManager/Params.xml" "$BACKUP/" 2>/dev/null || true
TARGET="$GameDir/Mods/WrathStateExport"
mkdir -p "$TARGET"
cp mod/bin/Release/net48/WrathStateExport.dll mod/Info.json "$TARGET/"
echo "Installed to $TARGET (backup: $PWD/$BACKUP). Restart the game."
