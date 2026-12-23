# Сборка релиза musisland: один exe (без установленного .NET) + установщик.
#   .\build.ps1            — версия берётся из musisland.csproj
#   .\build.ps1 -Version 1.2.0
# Результат: publish\musisland.exe и dist\ORBIT-setup-<версия>.exe
param([string]$Version)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not $Version) { $Version = ([xml](Get-Content musisland.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
Write-Host "musisland $Version"

# Самодостаточная сборка: у пользователя не обязан стоять .NET.
# Без EnableCompressionInSingleFile: сжатый exe распаковывается в память при каждом запуске
# (замерено: 160 МБ RAM против 73 МБ). Место экономит установщик — он сам жмёт файл LZMA.
dotnet publish musisland.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:Version=$Version -o publish
if ($LASTEXITCODE) { throw "dotnet publish failed" }

$iscc = @(
  "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
  "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
  "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 не найден (winget install JRSoftware.InnoSetup)" }

& $iscc /Q "/DAppVersion=$Version" installer\musisland.iss
if ($LASTEXITCODE) { throw "ISCC failed" }
# Версії до 2.1.0 включно шукають у релізі саме musisland-setup-*: той самий файл під старим іменем, інакше вони не побачать оновлення
Copy-Item "dist\ORBIT-setup-$Version.exe" "dist\musisland-setup-$Version.exe" -Force
Get-ChildItem dist, publish\musisland.exe | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
