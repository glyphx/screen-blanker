# Builds ScreenBlanker.exe from src\ with the C# compiler that ships with Windows (no SDK needed).
#
#   .\build.ps1              build ScreenBlanker.exe next to this script
#   .\build.ps1 -Restart     stop the running copy, build, and start it again
#   .\build.ps1 -TestBuild   build ScreenBlanker-test.exe, which logs every kind of activity once a
#                            second (for tests; run it with --settings <test.ini> --log)
param([switch]$Restart, [switch]$TestBuild)

$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$root = $PSScriptRoot
$exe  = Join-Path $root ($(if ($TestBuild) { 'ScreenBlanker-test.exe' } else { 'ScreenBlanker.exe' }))

$cscArgs = @('-nologo', '-codepage:65001', '-target:winexe', "-out:$exe", "-recurse:$root\src\*.cs")
if ($TestBuild) { $cscArgs += '-define:VERBOSE' }

if ($Restart -and -not $TestBuild -and (Get-Process ScreenBlanker -ErrorAction SilentlyContinue)) {
    # Ask the running copy to exit cleanly: it undoes any standby and wakes its screens first.
    Start-Process $exe -ArgumentList '--exit' -Wait
    Start-Sleep -Milliseconds 500
    $still = Get-Process ScreenBlanker -ErrorAction SilentlyContinue
    if ($still) {
        # An older copy without --exit support: stop it. The new copy started below undoes any
        # standby the old one recorded in the settings file.
        Write-Warning 'The running copy did not exit cleanly; stopping it.'
        $still | Stop-Process -Force
        Start-Sleep -Seconds 1
    }
}

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { Write-Error 'Build failed.'; exit $LASTEXITCODE }
"Built $exe"

if ($Restart -and -not $TestBuild) {
    Start-Process $exe
    'Started ScreenBlanker.'
}
