param([string]$ExePath = '', [string]$OutputDirectory = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $ExePath) { $ExePath = Join-Path $root 'WinFileOrganizer.App\bin\Release\net10.0-windows\WinFileOrganizer.App.exe' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root ("artifacts\screens-" + [Guid]::NewGuid().ToString('N').Substring(0,8)) }
$ExePath = (Resolve-Path -LiteralPath $ExePath).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
foreach ($tab in @('monitor','rules','search')) {
    $png = Join-Path $OutputDirectory ($tab + '.png')
    if (Test-Path -LiteralPath $png) { throw "Refusing to overwrite: $png" }
    $options = @('--demo', "--demo-tab=$tab", ('"--demo-root=' + $OutputDirectory + '"'), ('"--demo-screenshot=' + $png + '"'), '--demo-exit')
    $process = Start-Process -FilePath $ExePath -ArgumentList $options -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(30000)) {
        Stop-Process -InputObject $process
        throw "Demo screenshot timed out for $tab."
    }
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $png)) { throw "Demo screenshot failed for $tab" }
    Get-Item -LiteralPath $png | Select-Object Name, FullName, Length
}
