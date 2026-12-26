# publish klasörüne tek dosyalık UdpRadio.exe üretir.
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot\src\UdpRadio" -c Release -r win-x64 --self-contained -o "$PSScriptRoot\publish" `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
exit $LASTEXITCODE
