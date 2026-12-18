# Самотест AirBridge на одному ПК (127.0.0.1): прийом, Unicode, конфлікт імен, великий файл, скасування.
#   .\selftest.ps1            (великий файл 1 ГБ; -BigMB 100 для швидкого прогону)
param([int]$BigMB = 1024)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet build -nologo -v q | Out-Null
$exe = "$PSScriptRoot\bin\Debug\net10.0\airbridge.exe"
$t = Join-Path ([IO.Path]::GetTempPath()) "airbridge-selftest"
Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue
$src, $inbox = "$t\src", "$t\inbox"
New-Item -ItemType Directory $src, $inbox | Out-Null
$fail = 0
function Check($ok, $what) { if ($ok) { Write-Host "  OK   $what" -ForegroundColor Green } else { Write-Host "  FAIL $what" -ForegroundColor Red; $script:fail++ } }
function Hash($p) { (Get-FileHash $p -Algorithm SHA256).Hash }

& $exe check | Out-Null; Check ($LASTEXITCODE -eq 0) "безпечні імена і відсутність перезапису"

[IO.File]::WriteAllText("$src\Звіт 2026 — фінал.txt", "привіт, ORBIT 🚀")
$rnd = New-Object byte[] (5MB); (New-Object Random 1).NextBytes($rnd); [IO.File]::WriteAllBytes("$src\photo.jpg", $rnd)
$big = "$src\big.bin"
$fs = [IO.File]::Create($big); $buf = New-Object byte[] (1MB)
for ($i = 0; $i -lt $BigMB; $i++) { $buf[0] = $i % 256; $fs.Write($buf, 0, $buf.Length) }; $fs.Close()

$srv = Start-Process $exe -ArgumentList "serve --port 53318 --dir `"$inbox`" --data `"$t\dataA`" --alias Test-Receiver" -PassThru -WindowStyle Hidden -RedirectStandardOutput "$t\server.log"
Start-Sleep 2
try {
    & $exe send 127.0.0.1:53318 "$src\Звіт 2026 — фінал.txt" "$src\photo.jpg" --data "$t\dataB" | Out-Null
    Check ($LASTEXITCODE -eq 0) "відправка двох файлів"
    Check ((Test-Path "$inbox\Звіт 2026 — фінал.txt") -and (Get-Content "$inbox\Звіт 2026 — фінал.txt" -Raw -Encoding utf8) -eq "привіт, ORBIT 🚀") "Unicode-ім'я і вміст"
    Check ((Hash "$inbox\photo.jpg") -eq (Hash "$src\photo.jpg")) "photo.jpg 5 МБ, SHA-256 збігається"

    & $exe send 127.0.0.1:53318 "$src\photo.jpg" --data "$t\dataB" | Out-Null
    Check ((Test-Path "$inbox\photo (1).jpg") -and (Hash "$inbox\photo.jpg") -eq (Hash "$src\photo.jpg")) "повторна передача → photo (1).jpg, оригінал не перезаписано"

    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $exe send 127.0.0.1:53318 $big --data "$t\dataB" | Out-Null
    $sec = $sw.Elapsed.TotalSeconds
    Check ($LASTEXITCODE -eq 0 -and (Hash "$inbox\big.bin") -eq (Hash $big)) ("великий файл {0} МБ, {1:0.0} с з хешуванням" -f $BigMB, $sec)

    # Скасування: обриваємо відправника посеред передачі — у папці не має лишитися ні файла, ні .part
    Remove-Item "$inbox\big.bin"
    $snd = Start-Process $exe -ArgumentList "send 127.0.0.1:53318 `"$big`" --data `"$t\dataB`"" -PassThru -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Get-ChildItem $inbox -Force -Filter *.part) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
    Start-Sleep -Milliseconds 300
    Stop-Process $snd -Force
    Start-Sleep 2
    Check (-not (Test-Path "$inbox\big.bin") -and -not (Get-ChildItem $inbox -Force -Filter *.part)) "обрив посеред передачі: недокачаний файл прибрано"

    & $exe send 127.0.0.1:53318 "$src\photo.jpg" --data "$t\dataB" | Out-Null
    Check ($LASTEXITCODE -eq 0) "після обриву отримувач знову приймає"
}
finally { Stop-Process $srv -Force -ErrorAction SilentlyContinue }

if ($fail) { Write-Host "Лог отримувача: $t\server.log"; exit 1 }
Write-Host "Усі перевірки пройдено." -ForegroundColor Green
Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue
