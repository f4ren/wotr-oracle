# Windows counterpart of install.sh: builds the mod, backs up the Mods folder and installs it.
# Set $env:GameDir if the game is not in Steam's default folder.
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$game = if ($env:GameDir) { $env:GameDir } else { "${env:ProgramFiles(x86)}\Steam\steamapps\common\Pathfinder Second Adventure" }
if (-not (Test-Path "$game\Wrath_Data\Managed")) { throw "Game not found in '$game'. Set `$env:GameDir." }
$env:GameDir = $game

dotnet build mod -c Release -v quiet --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

if (Test-Path "$game\Mods") {
    $backup = "backups\" + (Get-Date -Format "yyyyMMdd-HHmmss")
    New-Item -ItemType Directory -Force $backup | Out-Null
    Copy-Item "$game\Mods" "$backup\Mods" -Recurse
}
$target = "$game\Mods\WrathStateExport"
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "mod\bin\Release\net48\WrathStateExport.dll", "mod\Info.json" $target -Force
Write-Host "Installed to $target. Restart the game."
