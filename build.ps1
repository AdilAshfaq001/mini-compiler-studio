# Builds the whole solution with the project-local SDK.
. "$PSScriptRoot\env.ps1"
dotnet build "$PSScriptRoot\CompilerStudio.sln" -c Release
