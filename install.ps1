#Requires -RunAsAdministrator
# Builds GameAssist into Program Files and adds a Start menu shortcut.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:ProgramFiles 'GameAssist'

Get-Process GameAssist -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish (Join-Path $PSScriptRoot 'GameAssist.csproj') -c Release -r win-x64 --self-contained false -o $target
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\GameAssist.lnk'))
$link.TargetPath = Join-Path $target 'GameAssist.exe'
$link.Save()
Write-Host "Installed to $target. Start 'GameAssist' from the Start menu."
