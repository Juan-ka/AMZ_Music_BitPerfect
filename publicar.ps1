# Publica AmazonBitPerfect como un único .exe autónomo (lleva .NET dentro, no hay
# que instalar nada) en la carpeta .\publish. Uso:  .\publicar.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'publish'

dotnet test (Join-Path $root 'tests\AmazonBitPerfect.Tests') --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Las pruebas fallan: no publico.' }

dotnet publish (Join-Path $root 'src\AmazonBitPerfect.App') --nologo -v q `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=embedded `
    -o $out
if ($LASTEXITCODE -ne 0) { throw 'La publicación ha fallado.' }

$exe = Get-Item (Join-Path $out 'AmazonBitPerfect.exe')
'{0} ({1:N0} MB)' -f $exe.FullName, ($exe.Length / 1MB)
