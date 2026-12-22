# Produces dist\MiniCompilerStudio.exe — a single self-contained file that runs on any 64-bit Windows PC (no .NET install needed).
. "$PSScriptRoot\env.ps1"
dotnet publish "$PSScriptRoot\src\CompilerStudio\CompilerStudio.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    -o "$PSScriptRoot\dist"
