# USB-HAZIRLA.ps1 - Kurulum USB'sini hazirlar (USB-HAZIRLAMA.txt'deki duzene gore)
# Kullanim: bu klasorde sag tik -> PowerShell ile calistir (veya: powershell -ExecutionPolicy Bypass -File USB-HAZIRLA.ps1)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Set-Location $root

Write-Output "== 1/4 Derleniyor (Release) =="
dotnet build "Security-BackgroundService.sln" -c Release -v minimal
if ($LASTEXITCODE -ne 0) { Write-Output "HATA: Derleme basarisiz. Calisan kilit programi varsa kapatip tekrar deneyin."; pause; exit 1 }
dotnet publish "kur\kur.vbproj" -c Release -v minimal
if ($LASTEXITCODE -ne 0) { Write-Output "HATA: kur publish basarisiz."; pause; exit 1 }
dotnet publish "TahtaController\TahtaController.vbproj" -c Release -v minimal
if ($LASTEXITCODE -ne 0) { Write-Output "HATA: controller publish basarisiz."; pause; exit 1 }
dotnet publish "TahtaAgent\TahtaAgent.vbproj" -c Release -v minimal
if ($LASTEXITCODE -ne 0) { Write-Output "HATA: agent publish basarisiz."; pause; exit 1 }

$main = Join-Path $root "akıllıtahtakilit-yenijenerasyon\bin\Release\net10.0-windows7.0"
$kurPub = Join-Path $root "kur\bin\Release\net10.0-windows\win-x64\publish"
$ctlPub = Join-Path $root "TahtaController\bin\Release\net10.0-windows\win-x64\publish"
$agPub = Join-Path $root "TahtaAgent\bin\Release\net10.0-windows\win-x64\publish"
$usb  = Join-Path $root "USB"

Write-Output "== 2/4 yedek.dat kontrolu =="
$yedek = Join-Path $main "yedek.dat"
if (-not (Test-Path -LiteralPath $yedek)) { Write-Output "HATA: yedek.dat yok. Once uretin (tray -> Yedek Kod Uret ya da dagitim dosyalarindan kopyalayin)."; pause; exit 1 }
$j = Get-Content -LiteralPath $yedek -Raw | ConvertFrom-Json
$used = @($j | Where-Object { $_.Used }).Count
if ($used -gt 0) {
    Write-Output ("HATA: yedek.dat icinde {0} tuketilmis kod var! Sifir havuz uretmeden USB hazirlanmaz." -f $used)
    pause; exit 1
}
Write-Output ("yedek.dat temiz: {0} kod, tuketim yok." -f $j.Count)

Write-Output "== 3/4 USB klasoru yaziliyor =="
# secret.dat / boards.json kalici: USB silinmeden once kenara alinir, sonra geri konur.
$koru = @{}
foreach ($k In @("secret.dat", "boards.json", "totp-secret.txt")) {
    $kp = Join-Path $usb $k
    if (Test-Path -LiteralPath $kp) { $koru[$k] = Get-Content -LiteralPath $kp -Raw -ErrorAction SilentlyContinue }
}
# yedek-dagitim (basili zarflar) bin'de degil USB kokunde yasanir: bin silinse de kaybolmaz.
$dagitimYedek = Join-Path $usb "yedek-dagitim"
$dagitimBin = Join-Path $main "yedek-dagitim"
if ((Test-Path -LiteralPath $dagitimBin) -and (Get-ChildItem -LiteralPath $dagitimBin -Filter "yedek-blok-*.txt" -ErrorAction SilentlyContinue | Measure-Object | Select-Object -ExpandProperty Count) -gt 0) {
    if (Test-Path -LiteralPath $dagitimYedek) { Remove-Item -LiteralPath $dagitimYedek -Recurse -Force }
    Copy-Item -LiteralPath $dagitimBin -Destination $dagitimYedek -Recurse -Force
    Write-Output "Yedeklendi: USB\yedek-dagitim (basili zarflar)"
}
$totpYok = -not $koru.ContainsKey("totp-secret.txt")
if (Test-Path -LiteralPath $usb) { Remove-Item -LiteralPath $usb -Recurse -Force }
New-Item -ItemType Directory -Force -Path $usb | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $usb "payload") | Out-Null
foreach ($x in @("kur.exe")) {
    Copy-Item -LiteralPath (Join-Path $kurPub $x) -Destination $usb
}
foreach ($x in @("TahtaAgent.exe")) {
    Copy-Item -LiteralPath (Join-Path $agPub $x) -Destination $usb
}
foreach ($x in @("TahtaController.exe")) {
    Copy-Item -LiteralPath (Join-Path $ctlPub $x) -Destination $usb
}
foreach ($x in @("Security-BackgroundService.exe", "Security-BackgroundService.dll", "Security-BackgroundService.runtimeconfig.json", "Security-BackgroundService.deps.json", "QRCoder.dll", "LibVLCSharp.dll", "LibVLCSharp.WinForms.dll", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "keepalive.exe", "keepalive.dll", "keepalive.runtimeconfig.json", "keepalive.deps.json", "yedek.dat")) {
    Copy-Item -LiteralPath (Join-Path $main $x) -Destination (Join-Path $usb "payload")
}
# Native bagimliliklar SADECE win-x64 (tahta mimarisi): libvlc (LibVLCSharp) + WebView2Loader.
foreach ($d in @("libvlc\win-x64", "runtimes\win-x64")) {
    $kaynak = Join-Path $main $d
    if (-not (Test-Path -LiteralPath $kaynak)) { Write-Output "HATA: $d yok, once Release derleyin."; pause; exit 1 }
    $hedefKlasor = Join-Path $usb "payload\$d"
    if (Test-Path -LiteralPath $hedefKlasor) { Remove-Item -LiteralPath $hedefKlasor -Recurse -Force }
    Copy-Item -LiteralPath $kaynak -Destination $hedefKlasor -Recurse -Force
}
# Ajan da payload ile gider: updater/recover bat'lari ajani da yeniler (konsol penceresi tarihe karisir).
Copy-Item -LiteralPath (Join-Path $agPub "TahtaAgent.exe") -Destination (Join-Path $usb "payload")
$surum = (Get-Date).ToUniversalTime().ToString("yyyy.MM.dd.HHmm")
Set-Content -LiteralPath (Join-Path $usb "payload\version.txt") -Value $surum -NoNewline -Encoding ASCII
Write-Output ("Surum: $surum")
# ayarlar.txt artik kullanilmiyor (duyuru yalnizca controller push ile).
# Korunan dosyalar geri konur; totp-secret.txt ilk kez OKUL-SECRET.txt'ten uretilir.
foreach ($k In @("secret.dat", "boards.json")) {
    if ($koru.ContainsKey($k) -and $koru[$k] -ne $null) {
        Set-Content -LiteralPath (Join-Path $usb $k) -Value $koru[$k] -NoNewline
        Write-Output ("Korundu: $k")
    }
}
if ($totpYok) {
    try {
        $okul = Get-Content -LiteralPath (Join-Path $root "OKUL-SECRET.txt") -Raw -ErrorAction Stop
        $m = [regex]::Match($okul, "(?m)^Secret \(Base32\):\s*([A-Z2-7 ]+)")
        if ($m.Success) {
            $s = $m.Groups[1].Value.Replace(" ", "").Trim()
            if ($s.Length -ge 16) {
                Set-Content -LiteralPath (Join-Path $usb "totp-secret.txt") -Value $s -NoNewline -Encoding ASCII
                Write-Output "Uretildi: USB\totp-secret.txt (OKUL-SECRET.txt'ten)"
            }
        }
    } catch { Write-Output "UYARI: totp-secret.txt uretilemedi (OKUL-SECRET.txt okunamadi)." }
} else {
    Set-Content -LiteralPath (Join-Path $usb "totp-secret.txt") -Value $koru["totp-secret.txt"] -NoNewline
    Write-Output "Korundu: totp-secret.txt"
}

Write-Output "== 4/4 Dogrulama =="
Get-ChildItem -LiteralPath $usb -Recurse -File | Select-Object @{N="Dosya"; E={ $_.FullName.Replace($usb, "USB") }}, Length | Format-Table -AutoSize
Write-Output "HAZIR: USB klasorunu oldugu gibi bellege kopyalayin. Detay: USB-HAZIRLAMA.txt"
pause
