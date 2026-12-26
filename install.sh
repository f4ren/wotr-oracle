#!/bin/zsh
# Baut die Mod, sichert den Mods-Ordner samt UMM-Einstellungen und installiert nach Wrath.app/Mods.
set -e
cd "${0:A:h}"
GAME="$HOME/Library/Application Support/Steam/steamapps/common/Pathfinder Second Adventure/Wrath.app"
TARGET="$GAME/Mods/WrathStateExport"
dotnet build mod -c Release -v quiet --nologo
BACKUP="backups/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$BACKUP"
cp -Rp "$GAME/Mods" "$BACKUP/Mods"
cp -p "$GAME/Contents/Resources/Data/Managed/UnityModManager/Params.xml" "$BACKUP/" 2>/dev/null || true
mkdir -p "$TARGET"
cp mod/bin/Release/net48/WrathStateExport.dll mod/Info.json "$TARGET/"
echo "Installiert nach $TARGET (Backup: $PWD/$BACKUP). Spiel neu starten."
