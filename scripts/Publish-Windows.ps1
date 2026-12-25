param([string]$OutputRoot = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputRoot) { $OutputRoot = Join-Path $root 'artifacts\publish' }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$project = Join-Path $root 'WinFileOrganizer.App\WinFileOrganizer.App.csproj'

foreach ($package in @(
    @{ Name = 'framework'; SelfContained = 'false'; Compress = 'false' }
    @{ Name = 'self-contained'; SelfContained = 'true'; Compress = 'true' }
)) {
    $out = Join-Path $OutputRoot $package.Name
    # Separate MSBuild caches so switching runtime lanes never reuses a bundled apphost.
    $build = Join-Path $OutputRoot ('.build-' + $package.Name)
    $buildArgs = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', $package.SelfContained, '-o', $out,
        "-p:SelfContained=$($package.SelfContained)", "-p:PublishSelfContained=$($package.SelfContained)", "-p:ArtifactsPath=$build",
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        "-p:EnableCompressionInSingleFile=$($package.Compress)", '-p:DebugSymbols=false', '-p:DebugType=none')
    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $($package.Name)" }
    $files = @(Get-ChildItem -LiteralPath $out -Force)
    if ($files.Count -ne 1 -or $files[0].Name -ne 'WinFileOrganizer.App.exe' -or $files[0].PSIsContainer) {
        throw "$out must contain only WinFileOrganizer.App.exe. Use a new OutputRoot if the folder contains older files."
    }
    $manifestPath = Join-Path $build 'bin\WinFileOrganizer.App\release_win-x64\WinFileOrganizer.App.runtimeconfig.json'
    $runtime = (Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json).runtimeOptions
    $embedded = @($runtime.includedFrameworks | Where-Object { $_.name -eq 'Microsoft.WindowsDesktop.App' }).Count -gt 0
    $external = @($runtime.frameworks | Where-Object { $_.name -eq 'Microsoft.WindowsDesktop.App' }).Count -gt 0
    if (($package.Name -eq 'self-contained' -and (-not $embedded -or $external)) -or
        ($package.Name -eq 'framework' -and (-not $external -or $embedded))) {
        throw "Unexpected runtime configuration for $($package.Name)"
    }
    Get-Item -LiteralPath (Join-Path $out 'WinFileOrganizer.App.exe') | Select-Object Name, FullName, Length
}
