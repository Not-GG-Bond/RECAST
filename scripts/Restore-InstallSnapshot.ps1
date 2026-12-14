param(
    [Parameter(Mandatory=$true)][string]$Snapshot,
    [Parameter(Mandatory=$true)][string]$DeployedManifest
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$snapshotPath = (Resolve-Path -LiteralPath $Snapshot).Path
$record = Get-Content -LiteralPath (Join-Path $snapshotPath 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$deployment = Get-Content -LiteralPath $DeployedManifest -Raw -Encoding UTF8 | ConvertFrom-Json
$targetPath = [IO.Path]::GetFullPath($record.target).TrimEnd('\')
if ([IO.Path]::GetFullPath($deployment.target).TrimEnd('\') -ne $targetPath) { throw 'Deployment and snapshot targets differ.' }
if ((Split-Path -Leaf $targetPath) -ne 'RECAST' -or -not (Test-Path -LiteralPath (Join-Path $targetPath 'RECAST.exe'))) { throw 'Expected a RECAST installation.' }
$running = Get-CimInstance Win32_Process -Filter "Name='RECAST.exe'" | Where-Object { $_.ExecutablePath -and [IO.Path]::GetFullPath($_.ExecutablePath) -eq (Join-Path $targetPath 'RECAST.exe') }
if ($running) { throw 'The target plugin host is running. This restore never stops Photoshop or any host automatically.' }
function Safe-Target([string]$relative) {
    $path = [IO.Path]::GetFullPath((Join-Path $targetPath $relative))
    if (-not $path.StartsWith($targetPath + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Manifest path escapes target.' }
    return $path
}
function File-Sha256([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose(); $stream.Dispose() }
}
$archivePath = Join-Path $snapshotPath 'installed-files.zip'
if ((File-Sha256 $archivePath) -ne $record.archiveSha256) { throw 'Backup archive hash mismatch.' }
$archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    # Validate all backup bytes before modifying the target.
    foreach ($item in $record.files.PSObject.Properties) {
        $null = Safe-Target $item.Name
        $entry = $archive.GetEntry($item.Name)
        if (-not $entry) { throw ('Missing backup file: ' + $item.Name) }
        $stream = $entry.Open(); $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
        finally { $sha.Dispose(); $stream.Dispose() }
        if ($hash -ne $item.Value) { throw ('Backup file hash mismatch: ' + $item.Name) }
    }
    # Never overwrite a file modified since deployment (including older local
    # files carried by the snapshot but not replaced by this candidate).
    foreach ($item in $record.files.PSObject.Properties) {
        $path = Safe-Target $item.Name
        if (Test-Path -LiteralPath $path) {
            $currentHash = File-Sha256 $path
            $deployedItem = $deployment.files.PSObject.Properties[$item.Name]
            if ($currentHash -ne $item.Value -and (-not $deployedItem -or $currentHash -ne $deployedItem.Value)) {
                throw ('Existing file changed; refusing overwrite: ' + $item.Name)
            }
        }
    }
    # Only remove added files recorded by this deployment, never arbitrary data.
    foreach ($item in $deployment.files.PSObject.Properties) {
        $path = Safe-Target $item.Name
        if (-not $record.files.PSObject.Properties[$item.Name] -and (Test-Path -LiteralPath $path)) {
            if ((File-Sha256 $path) -ne $item.Value) { throw ('Added deployment file changed; refusing removal: ' + $item.Name) }
        }
    }
    foreach ($item in $record.files.PSObject.Properties) {
        $path = Safe-Target $item.Name
        # Loaded native launchers may be byte-identical and locked by Photoshop.
        # Preserve them rather than opening identical bytes for overwrite.
        if ((Test-Path -LiteralPath $path) -and (File-Sha256 $path) -eq $item.Value) { continue }
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($item.Name), $path, $true)
    }
    foreach ($item in $deployment.files.PSObject.Properties) {
        $path = Safe-Target $item.Name
        if (-not $record.files.PSObject.Properties[$item.Name] -and (Test-Path -LiteralPath $path)) { Remove-Item -LiteralPath $path }
    }
    foreach ($item in $record.files.PSObject.Properties) {
        if ((File-Sha256 (Safe-Target $item.Name)) -ne $item.Value) { throw ('Restore verification failed: ' + $item.Name) }
    }
    Write-Output 'Files restored and verified. No process was started, activated, or stopped. Actual loaded version has not been verified.'
} finally { $archive.Dispose() }
