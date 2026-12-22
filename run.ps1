# Builds (if needed) and launches Mini Compiler Studio.
. "$PSScriptRoot\env.ps1"
dotnet run --project "$PSScriptRoot\src\CompilerStudio\CompilerStudio.csproj" -c Release
