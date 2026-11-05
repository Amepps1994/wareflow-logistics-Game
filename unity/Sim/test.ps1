# Build and run the simulation's tests (pwsh). Extra arguments go to `dotnet test`, e.g. ./test.ps1 --filter LayoutTests
# The C# compiler server is left on: a cold compiler start costs a minute or two on some machines (scanners, sandboxes),
# a warm one a fraction of a second. It outlives the run for a few minutes, so a script that waits on this one should
# wait for this process only and redirect both of its outputs (Start-Process -RedirectStandardOutput/-Error, then
# WaitForExit), or it waits for the server too.
Push-Location $PSScriptRoot
try {
    dotnet test WareFlow.Sim.Tests/WareFlow.Sim.Tests.csproj -nologo @args
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
