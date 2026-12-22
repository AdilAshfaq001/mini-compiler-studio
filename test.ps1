# Runs every built-in valid / invalid test case through all compiler phases and checks the outcome.
. "$PSScriptRoot\env.ps1"
dotnet run --project "$PSScriptRoot\tests\SmokeTest\SmokeTest.csproj" -c Release -- $args
