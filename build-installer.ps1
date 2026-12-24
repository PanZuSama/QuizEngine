<#
.SYNOPSIS
    Baut die komplette QuizEngine Release-Distribution:
    1. Führt Unit-Tests aus (optional überspringbar)
    2. Kompiliert die eigenständige Single-File QuizEngine.exe (.NET 8 Self-Contained)
    3. Lädt bei Bedarf offizielles cloudflared.exe (Apache-2.0) für den 1-Klick Discord-Buzzer
    4. Signiert Binaries optional via Windows Authenticode (PFX oder Cert-Thumbprint, K4 / S4)
    5. Erstellt den klassischen Windows-Installer dist\QuizEngine-Setup.exe (Inno Setup 6)
    6. Erstellt das Velopack-Delta-Release in dist\velopack\ (K13 / L9) inkl. Setup, .nupkg & releases.win.json
    7. Erzeugt dist\QuizEngine.exe (portabel) + dist\SHA256SUMS.txt
#>
param(
    [string]$Version = "",
    [switch]$SkipTests,
    [switch]$SkipCloudflared,
    [switch]$SkipVelopack,
    [string]$CertPath = "",
    [System.Security.SecureString]$CertPassword = $null,
    [string]$CertThumbprint = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [string]$GitHubToken = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$CsprojPath = Join-Path $RepoRoot "QuizEngine\QuizEngine.csproj"
$SlnPath = Join-Path $RepoRoot "QuizEngine.sln"
$PublishDir = Join-Path $RepoRoot "publish"
$VelopackPublishDir = Join-Path $RepoRoot "publish-velopack"
$DistDir = Join-Path $RepoRoot "dist"
$VelopackDistDir = Join-Path $DistDir "velopack"
$IssPath = Join-Path $RepoRoot "installer\QuizEngine.iss"
$IconPath = Join-Path $RepoRoot "QuizEngine\Assets\app.ico"

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $kitsRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $candidate = Get-ChildItem -Path $kitsRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\x64\\signtool\.exe$" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($candidate) { return $candidate.FullName }
    }
    return $null
}

function Resolve-CertPasswordPlain {
    if ($null -ne $CertPassword -and $CertPassword.Length -gt 0) {
        $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($CertPassword)
        try { return [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
        finally { [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    }
    if (-not [string]::IsNullOrWhiteSpace($env:SIGNING_CERT_PASSWORD)) {
        return $env:SIGNING_CERT_PASSWORD
    }
    return ""
}

function Get-SignToolParamString {
    if (-not [string]::IsNullOrWhiteSpace($CertPath)) {
        if (-not (Test-Path $CertPath)) { throw "Signatur-Zertifikat nicht gefunden: $CertPath" }
        $plainPw = Resolve-CertPasswordPlain
        $pwArg = if (-not [string]::IsNullOrWhiteSpace($plainPw)) { "/p `"$plainPw`"" } else { "" }
        return "/f `"$CertPath`" $pwArg /fd SHA256 /tr `"$TimestampUrl`" /td SHA256"
    }
    if (-not [string]::IsNullOrWhiteSpace($CertThumbprint)) {
        return "/sha1 $CertThumbprint /fd SHA256 /tr `"$TimestampUrl`" /td SHA256"
    }
    return ""
}

function Invoke-AuthenticodeSign {
    param([string]$FilePath)
    if ([string]::IsNullOrWhiteSpace($CertPath) -and [string]::IsNullOrWhiteSpace($CertThumbprint)) {
        return
    }
    if (-not (Test-Path $FilePath)) { return }

    $signTool = Find-SignTool
    if (-not $signTool) {
        throw "Code-Signing wurde angefordert, aber signtool.exe (Windows 10/11 SDK) wurde nicht gefunden!"
    }

    $argsList = @("sign")
    if (-not [string]::IsNullOrWhiteSpace($CertPath)) {
        $argsList += @("/f", $CertPath)
        $plainPw = Resolve-CertPasswordPlain
        if (-not [string]::IsNullOrWhiteSpace($plainPw)) {
            $argsList += @("/p", $plainPw)
        }
    } else {
        $argsList += @("/sha1", $CertThumbprint)
    }
    $argsList += @("/fd", "SHA256", "/tr", $TimestampUrl, "/td", "SHA256", "/d", "QuizEngine", "/du", "https://github.com/PanZuSama/QuizEngine", $FilePath)

    Write-Host "  [Code-Signing] Signiere $(Split-Path -Leaf $FilePath)..." -ForegroundColor Cyan
    & $signTool @argsList
    if ($LASTEXITCODE -ne 0) { throw "Authenticode-Signatur fehlgeschlagen für $FilePath!" }
}

# 1. Version aus .csproj lesen, falls nicht explizit übergeben
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content $CsprojPath
    $Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = "3.2.0" }
}
$Version = $Version.TrimStart('v', 'V')
$verParts = ($Version -split '-')[0] -split '\.'
while ($verParts.Count -lt 4) { $verParts += '0' }
$FourPartVersion = ($verParts[0..3] -join '.')
$HasSigningConfig = (-not [string]::IsNullOrWhiteSpace($CertPath)) -or (-not [string]::IsNullOrWhiteSpace($CertThumbprint))
Write-Host "=== QuizEngine Release Builder (v$Version | Signing=$HasSigningConfig) ===" -ForegroundColor Cyan

# 2. Unit-Tests ausführen
if (-not $SkipTests) {
    Write-Host "`n[1/6] Führe Tests aus..." -ForegroundColor Yellow
    dotnet test $SlnPath -c Release --nologo --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Tests fehlgeschlagen! Release-Build abgebrochen." }
} else {
    Write-Host "`n[1/6] Tests übersprungen (-SkipTests)." -ForegroundColor DarkGray
}

# 3. Single-File Self-Contained QuizEngine.exe bauen (Portable + Inno Setup)
Write-Host "`n[2/6] Kompiliere Single-File QuizEngine.exe (v$Version)..." -ForegroundColor Yellow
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
if ($LASTEXITCODE -ne 0) { throw "dotnet publish (Single-File) fehlgeschlagen!" }

Invoke-AuthenticodeSign (Join-Path $PublishDir "QuizEngine.exe")

# 4. Offizielles cloudflared.exe für stabilen 1-Klick Discord-Buzzer bereitstellen
$CloudflaredPath = Join-Path $PublishDir "cloudflared.exe"
$BundleCfFlag = "0"
if (-not $SkipCloudflared) {
    Write-Host "`n[3/6] Prüfe cloudflared.exe (Discord-Buzzer HTTPS-Tunnel)..." -ForegroundColor Yellow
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
    Write-Host "`n[3/6] cloudflared-Bundling übersprungen (-SkipCloudflared)." -ForegroundColor DarkGray
}

# 5. Inno Setup 6 (ISCC.exe) finden & QuizEngine-Setup.exe bauen (klassischer Installer)
Write-Host "`n[4/6] Erstelle klassischen Windows-Installer (QuizEngine-Setup.exe)..." -ForegroundColor Yellow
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

$SetupDest = Join-Path $DistDir "QuizEngine-Setup.exe"
Invoke-AuthenticodeSign $SetupDest

# 6. K13 / L9: Velopack Delta-Paket bauen (Ordner-Publish für maximale binäre Zstd-Delta-Kompression!)
$vpkCmd = Get-Command vpk -ErrorAction SilentlyContinue
if (-not $SkipVelopack -and $vpkCmd) {
    Write-Host "`n[5/6] Erstelle Velopack Delta-Release (QuizEngine-win-Setup.exe + .nupkg)..." -ForegroundColor Yellow
    if (Test-Path $VelopackPublishDir) { Remove-Item $VelopackPublishDir -Recurse -Force }
    New-Item -ItemType Directory -Path $VelopackPublishDir | Out-Null

    dotnet publish $CsprojPath `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=false `
        -p:PublishReadyToRun=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -p:AssemblyVersion=$FourPartVersion `
        -p:FileVersion=$FourPartVersion `
        -o $VelopackPublishDir `
        --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (Velopack) fehlgeschlagen!" }

    if ($BundleCfFlag -eq "1" -and (Test-Path $CloudflaredPath)) {
        Copy-Item $CloudflaredPath (Join-Path $VelopackPublishDir "cloudflared.exe") -Force
    }
    foreach ($doc in @("LICENSE", "NOTICE", "README.md")) {
        $docSrc = Join-Path $RepoRoot $doc
        if (Test-Path $docSrc) { Copy-Item $docSrc (Join-Path $VelopackPublishDir $doc) -Force }
    }

    Invoke-AuthenticodeSign (Join-Path $VelopackPublishDir "QuizEngine.exe")

    if (Test-Path $VelopackDistDir) { Remove-Item $VelopackDistDir -Recurse -Force }
    New-Item -ItemType Directory -Path $VelopackDistDir | Out-Null

    # Vorheriges Velopack-Release von GitHub laden (falls vorhanden), damit vpk automatisch winzige Delta-Patches erzeugt
    $dlArgs = @("download", "github", "--repoUrl", "https://github.com/PanZuSama/QuizEngine", "--outputDir", $VelopackDistDir)
    if (-not [string]::IsNullOrWhiteSpace($GitHubToken)) {
        $dlArgs += @("--token", $GitHubToken)
    }
    Write-Host "  Prüfe vorheriges GitHub-Release für Delta-Patch-Erzeugung..." -ForegroundColor DarkGray
    try {
        & $vpkCmd.Source @dlArgs
        if ($LASTEXITCODE -ne 0) {
            Write-Host "  Hinweis: Kein vorheriger Velopack-Feed gefunden (erstes Velopack-Release -> erstellt Full-Paket)." -ForegroundColor DarkGray
        }
    } catch {
        Write-Host "  Hinweis: Vorheriger Velopack-Feed konnte nicht geladen werden ($($_.Exception.Message)) -> erstelle Full-Paket." -ForegroundColor DarkGray
    }

    $packArgs = @(
        "pack",
        "--packId", "QuizEngine",
        "--packTitle", "QuizEngine",
        "--packAuthors", "PanZuSama",
        "--packVersion", $Version,
        "--packDir", $VelopackPublishDir,
        "--mainExe", "QuizEngine.exe",
        "--icon", $IconPath,
        "--outputDir", $VelopackDistDir
    )
    $signParamStr = Get-SignToolParamString
    if (-not [string]::IsNullOrWhiteSpace($signParamStr)) {
        $packArgs += @("--signParams", $signParamStr)
    }

    & $vpkCmd.Source @packArgs
    if ($LASTEXITCODE -ne 0) { throw "Velopack (vpk pack) fehlgeschlagen!" }

    $vpkSetup = Join-Path $VelopackDistDir "QuizEngine-win-Setup.exe"
    if (Test-Path $vpkSetup) {
        Copy-Item $vpkSetup (Join-Path $DistDir "QuizEngine-win-Setup.exe") -Force
    }
} elseif ($SkipVelopack) {
    Write-Host "`n[5/6] Velopack übersprungen (-SkipVelopack)." -ForegroundColor DarkGray
} else {
    Write-Host "`n[5/6] Velopack CLI (vpk) nicht installiert - überspringe Delta-Paket (Installation: dotnet tool install -g vpk --version 1.2.161)." -ForegroundColor DarkGray
}

# 7. Portable EXE & SHA-256 Prüfsummen in dist\ ablegen
Write-Host "`n[6/6] Erstelle portable Kopie & SHA256SUMS.txt..." -ForegroundColor Yellow
$PortableDest = Join-Path $DistDir "QuizEngine.exe"
Copy-Item (Join-Path $PublishDir "QuizEngine.exe") $PortableDest -Force

$hashCandidates = @(
    $SetupDest,
    $PortableDest,
    (Join-Path $DistDir "QuizEngine-win-Setup.exe")
)
if (Test-Path $VelopackDistDir) {
    $currentNupkgs = Get-ChildItem -Path $VelopackDistDir -Filter "QuizEngine-$Version-*.nupkg" -ErrorAction SilentlyContinue
    foreach ($np in $currentNupkgs) { $hashCandidates += $np.FullName }
}

$hashLines = @()
foreach ($file in $hashCandidates) {
    if (Test-Path $file) {
        $h = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
        $hashLines += "$h  $(Split-Path -Leaf $file)"
    }
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines((Join-Path $DistDir "SHA256SUMS.txt"), $hashLines, $utf8NoBom)

Write-Host "`n=== FERTIG! Release-Dateien in $DistDir ===" -ForegroundColor Green
Get-ChildItem $DistDir -File | Select-Object Name, @{Name="MB";Expression={[math]::Round($_.Length / 1MB, 2)}}, LastWriteTime | Format-Table -AutoSize
if (Test-Path $VelopackDistDir) {
    Write-Host "Velopack-Feed in ${VelopackDistDir}:" -ForegroundColor Green
    Get-ChildItem $VelopackDistDir -File | Select-Object Name, @{Name="MB";Expression={[math]::Round($_.Length / 1MB, 2)}}, LastWriteTime | Format-Table -AutoSize
}
