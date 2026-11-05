# Build and run the simulation's tests (pwsh). Extra arguments go to `dotnet test`, e.g. ./test.ps1 --filter LayoutTests
# The build servers are off: left running they hold the console open after the run ends.
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$env:UseSharedCompilation = 'false'
Push-Location $PSScriptRoot
try {
    dotnet test WareFlow.Sim.Tests/WareFlow.Sim.Tests.csproj -nologo --disable-build-servers @args
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
