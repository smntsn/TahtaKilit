# GONDER-GUNCELLEME.ps1 - Tahtalara uzaktan guncelleme iter (push modeli)
# Kullanim:
#   powershell -ExecutionPolicy Bypass -File GONDER-GUNCELLEME.ps1 -Tahta 192.168.1.50 -Secret VTWS...
#   powershell -ExecutionPolicy Bypass -File GONDER-GUNCELLEME.ps1 -Tahta 192.168.1.50,192.168.1.51
# Secret verilmezse sorulur (ekranda gizlenmez, omuz sörfüne dikkat).
# Paket kaynagi: .\USB\payload + version.txt (once USB-HAZIRLA.ps1 calistirilmis olmali).
param(
    [Parameter(Mandatory = $true)][string[]]$Tahta,
    [int]$Port = 47820,
    [string]$Secret = ""
)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Set-Location $root

if ([string]::IsNullOrWhiteSpace($Secret)) {
    $Secret = Read-Host "Okul TOTP secret (Base32)"
}
$Secret = $Secret.Trim().Replace(" ", "").ToUpperInvariant()

function B32Coz([string]$s) {
    $A = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
    $c = $s.TrimEnd("=")
    $o = New-Object Collections.Generic.List[byte]
    $bits = 0; $val = 0
    foreach ($ch in $c.ToCharArray()) {
        $i = $A.IndexOf($ch)
        if ($i -lt 0) { throw "Base32 disi karakter: $ch" }
        $val = ($val -shl 5) -bor $i
        $bits += 5
        if ($bits -ge 8) { $bits -= 8; [void]$o.Add([byte](($val -shr $bits) -band 255)) }
    }
    return $o.ToArray()
}
function HmacHex([byte[]]$k, [string]$m) {
    $h = New-Object Security.Cryptography.HMACSHA1 @(,$k)
    $b = [Text.Encoding]::UTF8.GetBytes($m)
    return ([BitConverter]::ToString($h.ComputeHash($b))).Replace("-", "")
}
function ShaHex([string]$p) {
    $s = [Security.Cryptography.SHA256]::Create()
    $f = [System.IO.File]::OpenRead($p)
    try { return ([BitConverter]::ToString($s.ComputeHash($f))).Replace("-", "") }
    finally { $f.Close(); $s.Dispose() }
}
function SatirOku($rd) {
    return $rd.ReadLine()
}
function Gonder($ip, [byte[]]$zip, [string]$ver, [string]$sha, [byte[]]$sec) {
    $c = New-Object Net.Sockets.TcpClient
    try {
        $iar = $c.BeginConnect($ip, $Port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne(8000)) { return "BAGLANAMADI (8sn zaman asimi)" }
        $c.EndConnect($iar)
        $s = $c.GetStream()
        $s.ReadTimeout = 30000
        $s.WriteTimeout = 10000
        $wr = New-Object IO.StreamWriter($s, [Text.Encoding]::UTF8); $wr.AutoFlush = $true
        $rd = New-Object IO.StreamReader($s, [Text.Encoding]::UTF8)
        $ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $auth = HmacHex $sec ("$ver|$($zip.Length)|$sha|$ts")
        $wr.WriteLine((@{cmd = "ping" } | ConvertTo-Json -Compress))
        $pong = SatirOku $rd | ConvertFrom-Json
        if (-not $pong.ok) { return "PING-RED: $($pong.msg)" }
        $wr.WriteLine((@{cmd = "begin"; version = $ver; total = $zip.Length; sha = $sha; ts = $ts; auth = $auth } | ConvertTo-Json -Compress))
        $b = SatirOku $rd | ConvertFrom-Json
        if (-not $b.ok) { return "BEGIN-RED: $($b.msg)" }
        if ($b.msg -like "Zaten guncel*") { return "ATLANDI: $($b.msg)" }
        $n = 48 * 1024; $i = 0; $idx = 0
        while ($i -lt $zip.Length) {
            $k = [Math]::Min($n, $zip.Length - $i)
            $parca = [Convert]::ToBase64String($zip, $i, $k)
            $wr.WriteLine((@{cmd = "chunk"; index = $idx; base64 = $parca } | ConvertTo-Json -Compress))
            $r = SatirOku $rd | ConvertFrom-Json
            if (-not $r.ok) { return "CHUNK-RED ($idx): $($r.msg)" }
            $i += $k; $idx++
        }
        $wr.WriteLine((@{cmd = "end" } | ConvertTo-Json -Compress))
        $e = SatirOku $rd | ConvertFrom-Json
        if ($e.ok) { return "TAMAM: $($e.msg)" } else { return "END-RED: $($e.msg)" }
    }
    catch { return "HATA: $($_.Exception.Message)" }
    finally { try { $c.Close() } catch {} }
}

$sec = B32Coz $Secret
if ($sec.Length -lt 10) { Write-Output "HATA: Secret cok kisa."; exit 1 }

$pay = Join-Path $root "USB\payload"
$verF = Join-Path $pay "version.txt"
if (-not (Test-Path -LiteralPath $verF)) { Write-Output "HATA: USB\payload\version.txt yok. Once USB-HAZIRLA.ps1."; exit 1 }
$ver = (Get-Content -LiteralPath $verF -Raw).Trim()
$zipYol = Join-Path ([System.IO.Path]::GetTempPath()) "tahta-paket.zip"
if (Test-Path -LiteralPath $zipYol) { Remove-Item -LiteralPath $zipYol -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$ze = [System.IO.Compression.ZipFile]::Open($zipYol, "Create")
try {
    Get-ChildItem -LiteralPath $pay -File -Recurse -Force | Where-Object { $_.Name -ne "yedek-dagitim" } | ForEach-Object {
        $rel = $_.FullName.Substring($pay.Length).TrimStart('\', '/').Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($ze, $_.FullName, $rel) | Out-Null
    }
}
finally { $ze.Dispose() }
$zip = [System.IO.File]::ReadAllBytes($zipYol)
$sha = ShaHex $zipYol
Write-Output ("Paket: v$ver, {0} KB, SHA256 {1}..." -f ([int]($zip.Length / 1024)), $sha.Substring(0, 16))

foreach ($t in $Tahta) {
    Write-Output ("--- $t ---")
    Write-Output (Gonder $t $zip $ver $sha $sec)
}
Remove-Item -LiteralPath $zipYol -Force -ErrorAction SilentlyContinue
Write-Output "BITTI"
