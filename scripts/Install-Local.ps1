[CmdletBinding()]
param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$bin = Join-Path $root 'bin'
$installed = Join-Path $bin 'installed'
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$staged = Join-Path $bin "staged-$stamp"
$previous = Join-Path $bin "previous-$stamp"

foreach ($directory in @($bin, $installed)) {
    if (Test-Path -LiteralPath $directory) {
        $item = Get-Item -LiteralPath $directory -Force
        if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Expected a regular installation directory below the repository: $directory"
        }
    }
}

$processes = Get-Process -Name IijmioMcp.Desktop, IijmioMcp.Server -ErrorAction SilentlyContinue
$installPrefix = $installed + [IO.Path]::DirectorySeparatorChar
if ($processes | Where-Object { $_.Path -and $_.Path.StartsWith($installPrefix, [StringComparison]::OrdinalIgnoreCase) }) {
    throw 'Exit iijmio_mcp from the notification area and stop MCP clients using bin/installed before updating.'
}

$project = Join-Path $root 'src/IijmioMcp.Desktop/IijmioMcp.Desktop.csproj'
$publishOptions = @('publish', $project, '-c', 'Release', '--no-self-contained', '--output', $staged, '-m:1', '-nr:false')
if ($NoRestore) {
    $publishOptions += '--no-restore'
}
& dotnet @publishOptions
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code $LASTEXITCODE. Staging directory: $staged"
}

foreach ($relativePath in @(
    'IijmioMcp.Desktop.exe', 'IijmioMcp.Desktop.runtimeconfig.json',
    'mcp/IijmioMcp.Server.exe', 'mcp/IijmioMcp.Server.runtimeconfig.json', 'Demo/index.html'
)) {
    if (!(Test-Path -LiteralPath (Join-Path $staged $relativePath) -PathType Leaf)) {
        throw "The staged distribution is missing $relativePath."
    }
}

if (Test-Path -LiteralPath $installed) {
    [IO.Directory]::Move($installed, $previous)
}
try {
    [IO.Directory]::Move($staged, $installed)
}
catch {
    if (Test-Path -LiteralPath $previous) {
        [IO.Directory]::Move($previous, $installed)
    }
    throw
}

Write-Output "Installed: $installed"
if (Test-Path -LiteralPath $previous) {
    Write-Output "Previous build: $previous"
}
