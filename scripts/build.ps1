<#
.SYNOPSIS
    Compila, prueba, publica y empaqueta Caudalio en un solo paso.

.DESCRIPTION
    - Ejecuta la suite de pruebas de Caudalio.Core.Tests (salvo -SkipTests).
    - Publica el ejecutable autocontenido dist\Caudalio.exe (win-x64).
    - Crea el ZIP portable dist\Caudalio-<version>-win-x64.zip con LEEME y LICENSE.
    - Si se indica -Installer y existe Inno Setup 6, genera dist\Caudalio-Setup-<version>.exe.
    - Si se indica -Sign, firma los ejecutables con scripts\sign.ps1 (requiere certificado).
    - Genera dist\SHA256SUMS.txt con los hashes SHA-256.

.EJEMPLO
    ./scripts/build.ps1 -Installer
#>
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SkipTests,
    [switch]$Installer,
    [switch]$Sign
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$appProject = "src\Caudalio.App\Caudalio.App.csproj"
$testProject = "tests\Caudalio.Core.Tests\Caudalio.Core.Tests.csproj"
$propsFile = "Directory.Build.props"
$match = Select-String -Path $propsFile -Pattern "<Version>([^<]+)</Version>" | Select-Object -First 1
if (-not $match) { throw "No se encontro <Version> en $propsFile" }
$version = $match.Matches[0].Groups[1].Value

Write-Host "== Caudalio $version ($Runtime, $Configuration) ==" -ForegroundColor Cyan

if (-not $SkipTests) {
    Write-Host "-> Pruebas" -ForegroundColor Cyan
    dotnet test $testProject -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Las pruebas fallaron." }
}

Write-Host "-> Publicando ejecutable autocontenido" -ForegroundColor Cyan
dotnet publish $appProject -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false `
    -o dist --nologo
if ($LASTEXITCODE -ne 0) { throw "La publicacion fallo." }

if ($Sign) {
    Write-Host "-> Firmando Caudalio.exe" -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot "sign.ps1") -Path (Join-Path $root "dist\Caudalio.exe")
}

Write-Host "-> Creando ZIP portable" -ForegroundColor Cyan
$zipName = "Caudalio-$version-$Runtime.zip"
$zipPath = Join-Path $root "dist\$zipName"
$stage = Join-Path $env:TEMP ("caudalio-package-" + [Guid]::NewGuid().ToString("N"))
$folder = Join-Path $stage "Caudalio-$version"
New-Item -ItemType Directory -Force -Path $folder | Out-Null
Copy-Item "dist\Caudalio.exe", "dist\LEEME.txt", "LICENSE" -Destination $folder
Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
Compress-Archive -Path $folder -DestinationPath $zipPath -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue

$setupPath = $null
if ($Installer) {
    Write-Host "-> Generando instalador con Inno Setup" -ForegroundColor Cyan
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) {
        $cmd = Get-Command iscc -ErrorAction SilentlyContinue
        if ($cmd) { $iscc = $cmd.Source }
    }
    if (-not $iscc) { throw "No se encontro Inno Setup 6 (ISCC.exe). Instalalo o compila sin -Installer." }

    & $iscc "installer\Caudalio.iss" "/DMyAppVersion=$version"
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup fallo." }
    $setupPath = Join-Path $root "dist\Caudalio-Setup-$version.exe"

    if ($Sign) {
        Write-Host "-> Firmando instalador" -ForegroundColor Cyan
        & (Join-Path $PSScriptRoot "sign.ps1") -Path $setupPath
    }
}

Write-Host "-> Calculando SHA-256" -ForegroundColor Cyan
$files = @("dist\Caudalio.exe", "dist\$zipName")
if ($setupPath) { $files += "dist\Caudalio-Setup-$version.exe" }
$lines = foreach ($file in $files) {
    if (Test-Path $file) {
        $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $(Split-Path $file -Leaf)"
    }
}
$lines | Set-Content "dist\SHA256SUMS.txt" -Encoding ascii

Write-Host ""
Write-Host "Listo. Artefactos en dist\:" -ForegroundColor Green
Get-ChildItem dist -File | Where-Object { $_.Name -ne "LEEME.txt" } |
    ForEach-Object { "  {0,-40} {1,8:N2} MB" -f $_.Name, ($_.Length / 1MB) }
