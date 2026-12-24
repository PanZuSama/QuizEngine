<#
.SYNOPSIS
    Baut die komplette QuizEngine Release-Distribution:
    1. Führt Unit-Tests aus (optional überspringbar)
    2. Kompiliert die eigenständige Single-File QuizEngine.exe (.NET 8 Self-Contained)
    3. Lädt bei Bedarf offizielles cloudflared.exe (Apache-2.0) für den 1-Klick Discord-Buzzer
    4. Erstellt den Windows-Installer dist\QuizEngine-Setup.exe via Inno Setup 6
    5. Erzeugt dist\QuizEngine.exe (portabel) + dist\SHA256SUMS.txt
#>
param(
    [string]$Version = "",
    [switch]$SkipTests,
    [switch]$SkipCloudflared
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$CsprojPath = Join-Path $RepoRoot "QuizEngine\QuizEngine.csproj"
$SlnPath = Join-Path $RepoRoot "QuizEngine.sln"
$PublishDir = Join-Path $RepoRoot "publish"
$DistDir = Join-Path $RepoRoot "dist"
$IssPath = Join-Path $RepoRoot "installer\QuizEngine.iss"

# 1. Version aus .csproj lesen, falls nicht explizit übergeben
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $CsprojPath
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = "2.0.0" }
}
$Version = $Version.TrimStart('v', 'V')
$verParts = ($Version -split '-')[0] -split '\.'
while ($verParts.Count -lt 4) { $verParts += '0' }
$FourPartVersion = ($verParts[0..3] -join '.')
Write-Host "=== QuizEngine Release Builder (v$Version) ===" -ForegroundColor Cyan

# 2. Unit-Tests ausführen
if (-not $SkipTests) {
    Write-Host "`n[1/5] Führe Tests aus..." -ForegroundColor Yellow
    dotnet test $SlnPath -c Release --nologo --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Tests fehlgeschlagen! Release-Build abgebrochen." }
} else {
    Write-Host "`n[1/5] Tests übersprungen (-SkipTests)." -ForegroundColor DarkGray
}

# 3. Single-File Self-Contained QuizEngine.exe bauen
Write-Host "`n[2/5] Kompiliere Single-File QuizEngine.exe (v$Version)..." -ForegroundColor Yellow
if (Test-Path $PublishDir) {
    # cloudflared.exe behalten, falls bereits im Publish-Ordner gecacht
    Get-ChildItem $PublishDir -Exclude "cloudflared.exe" | Remove-Item -Recurse -Force
} else {
    New-Item -ItemType Directory -Path $PublishDir | Out-Null
}

dotnet publish $CsprojPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -p:AssemblyVersion=$FourPartVersion `
    -p:FileVersion=$FourPartVersion `
    -o $PublishDir `
    --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish fehlgeschlagen!" }

# 4. Offizielles cloudflared.exe für stabilen 1-Klick Discord-Buzzer bereitstellen
$CloudflaredPath = Join-Path $PublishDir "cloudflared.exe"
$BundleCfFlag = "0"
if (-not $SkipCloudflared) {
    Write-Host "`n[3/5] Prüfe cloudflared.exe (Discord-Buzzer HTTPS-Tunnel)..." -ForegroundColor Yellow
    $needDownload = $true
    if (Test-Path $CloudflaredPath) {
        $existingLen = (Get-Item $CloudflaredPath).Length
        if ($existingLen -gt 5000000) {
            Write-Host "  Vorhandenes cloudflared.exe gefunden ($([math]::Round($existingLen / 1MB, 1)) MB)." -ForegroundColor Green
            $needDownload = $false
        }
    }

    if ($needDownload) {
        $cfUrl = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe"
        $cfTemp = "$CloudflaredPath.tmp"
        Write-Host "  Lade offizielles cloudflared herunter: $cfUrl"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $cfUrl -OutFile $cfTemp -UseBasicParsing

        $dlInfo = Get-Item $cfTemp
        if ($dlInfo.Length -lt 5000000) {
            Remove-Item $cfTemp -Force -ErrorAction SilentlyContinue
            throw "Heruntergeladenes cloudflared.exe ist unerwartet klein ($($dlInfo.Length) Bytes)."
        }

        $bytes = [System.IO.File]::ReadAllBytes($cfTemp)
        if ($bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) {
            Remove-Item $cfTemp -Force -ErrorAction SilentlyContinue
            throw "Heruntergeladenes cloudflared.exe hat keinen gültigen Windows-PE-Header!"
        }

        Move-Item $cfTemp $CloudflaredPath -Force
        Write-Host "  cloudflared.exe erfolgreich geladen ($([math]::Round($dlInfo.Length / 1MB, 1)) MB)." -ForegroundColor Green
    }
    $BundleCfFlag = "1"
} else {
    Write-Host "`n[3/5] cloudflared-Bundling übersprungen (-SkipCloudflared)." -ForegroundColor DarkGray
}

# 5. Inno Setup 6 (ISCC.exe) finden & QuizEngine-Setup.exe bauen
Write-Host "`n[4/5] Erstelle Windows-Installer (QuizEngine-Setup.exe)..." -ForegroundColor Yellow
$isccCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = ($isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1)
if (-not $iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) wurde nicht gefunden. Installiere es z. B. per: winget install JRSoftware.InnoSetup"
}

if (-not (Test-Path $DistDir)) { New-Item -ItemType Directory -Path $DistDir | Out-Null }

& $iscc `
    "/DMyAppVersion=$Version" `
    "/DSourcePublishDir=$PublishDir" `
    "/DOutputDir=$DistDir" `
    "/DBundleCloudflared=$BundleCfFlag" `
    $IssPath
if ($LASTEXITCODE -ne 0) { throw "Inno Setup Build fehlgeschlagen!" }

# 6. Portable EXE & SHA-256 Prüfsummen in dist\ ablegen
Write-Host "`n[5/5] Erstelle portable Kopie & SHA256SUMS.txt..." -ForegroundColor Yellow
$PortableDest = Join-Path $DistDir "QuizEngine.exe"
Copy-Item (Join-Path $PublishDir "QuizEngine.exe") $PortableDest -Force

$SetupDest = Join-Path $DistDir "QuizEngine-Setup.exe"
$hashLines = @()
foreach ($file in @($SetupDest, $PortableDest)) {
    if (Test-Path $file) {
        $h = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
        $hashLines += "$h  $(Split-Path -Leaf $file)"
    }
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines((Join-Path $DistDir "SHA256SUMS.txt"), $hashLines, $utf8NoBom)

Write-Host "`n=== FERTIG! Release-Dateien in $DistDir ===" -ForegroundColor Green
Get-ChildItem $DistDir | Select-Object Name, @{Name="MB";Expression={[math]::Round($_.Length / 1MB, 2)}}, LastWriteTime | Format-Table -AutoSize
