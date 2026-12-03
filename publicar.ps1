# Genera dist\MouseKast.exe: un solo archivo que funciona en cualquier Windows 10/11 de 64 bits
# sin instalar .NET. Basta copiarlo y hacer doble clic.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet publish src/MouseKast/MouseKast.csproj -c Release -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o dist
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falló" }

Get-Item dist\MouseKast.exe | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
