<#
.SYNOPSIS
    Firma un ejecutable o instalador de Caudalio con Authenticode y sello de tiempo.

.DESCRIPTION
    No incluye ningun certificado: hay que aportar uno propio (OV/EV o Azure Trusted Signing).
    Variables de entorno o parametros:
      SIGNING_PFX_PATH     ruta a un .pfx en disco
      SIGNING_PFX_BASE64   o el .pfx en base64 (util en GitHub Actions como secreto)
      SIGNING_PFX_PASSWORD contrasena del .pfx
      SIGNING_TIMESTAMP_URL URL de sello de tiempo (por defecto DigiCert)

.EJEMPLO
    $env:SIGNING_PFX_PATH = "C:\certs\caudalio.pfx"
    $env:SIGNING_PFX_PASSWORD = "***"
    ./scripts/sign.ps1 -Path dist\Caudalio.exe
#>
param(
    [Parameter(Mandatory = $true)][string]$Path,
    [string]$PfxPath = $env:SIGNING_PFX_PATH,
    [string]$PfxBase64 = $env:SIGNING_PFX_BASE64,
    [string]$Password = $env:SIGNING_PFX_PASSWORD,
    [string]$TimestampUrl = $(if ($env:SIGNING_TIMESTAMP_URL) { $env:SIGNING_TIMESTAMP_URL } else { "http://timestamp.digicert.com" })
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $Path)) { throw "No existe el archivo a firmar: $Path" }

$signtool = (Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (-not $signtool) {
    $kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $kits) {
        $signtool = Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
    }
}
if (-not $signtool) { throw "No se encontro signtool.exe. Instala el Windows SDK." }

$tempPfx = $null
try {
    if ($PfxBase64) {
        $tempPfx = Join-Path ([System.IO.Path]::GetTempPath()) ("caudalio-sign-" + [Guid]::NewGuid().ToString("N") + ".pfx")
        [System.IO.File]::WriteAllBytes($tempPfx, [Convert]::FromBase64String($PfxBase64))
        $PfxPath = $tempPfx
    }

    if (-not $PfxPath -or -not (Test-Path $PfxPath)) {
        throw "No hay certificado: define SIGNING_PFX_PATH o SIGNING_PFX_BASE64."
    }

    & $signtool sign /fd SHA256 /td SHA256 /tr $TimestampUrl /f $PfxPath /p $Password $Path
    if ($LASTEXITCODE -ne 0) { throw "signtool sign fallo con codigo $LASTEXITCODE." }

    & $signtool verify /pa /v $Path
    if ($LASTEXITCODE -ne 0) { throw "La verificacion de firma fallo con codigo $LASTEXITCODE." }
}
finally {
    if ($tempPfx -and (Test-Path $tempPfx)) { Remove-Item $tempPfx -Force -ErrorAction SilentlyContinue }
}
