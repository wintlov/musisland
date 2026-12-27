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

# LICENSE.txt поруч із програмою: наша ліцензія + тексти компонентів, що всередині exe (MIT вимагає додавати їх до копій)
$packages = (dotnet nuget locals global-packages -l) -replace '^.*?global-packages:\s*', ''
$mit = (Get-Content LICENSE -Raw -Encoding UTF8) -replace '(?s)^.*?(?=Permission is hereby granted)', ''
$text = @((Get-Content LICENSE -Raw -Encoding UTF8), ('=' * 70), 'NAudio.Core, NAudio.Wasapi', 'MIT License', '', ([char]0xA9 + ' Mark Heath 2026'), '', $mit)
foreach ($name in 'microsoft.netcore.app', 'microsoft.windowsdesktop.app', 'microsoft.aspnetcore.app') {
  $pack = Get-ChildItem "$packages\$name.runtime.win-x64" -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1
  $files = @(Get-ChildItem $pack.FullName -File | Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.txt)?$' | Sort-Object Name)
  if (-not $files) { throw "Немає ліцензії в $($pack.FullName)" }
  foreach ($f in $files) { $text += ('=' * 70), "$name $($pack.Name): $($f.Name)", '', (Get-Content $f.FullName -Raw -Encoding UTF8) }
}
# Розпізнавання тексту: ONNX Runtime (MIT) і моделі PaddleOCR (Apache 2.0)
$ort = ([xml](Get-Content musisland.csproj)).SelectSingleNode("//PackageReference[@Include='Microsoft.ML.OnnxRuntime']").Version
foreach ($f in "$packages\microsoft.ml.onnxruntime\$ort\LICENSE", "$packages\microsoft.ml.onnxruntime\$ort\ThirdPartyNotices.txt", 'ocr\LICENSE.txt') {
  $text += ('=' * 70), "text recognition: $(Split-Path $f -Leaf)", '', (Get-Content $f -Raw -Encoding UTF8 -ErrorAction Stop)
}
$text -join "`r`n" | Set-Content publish\LICENSE.txt -Encoding UTF8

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
