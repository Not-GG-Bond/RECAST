param([string]$Target = $PSScriptRoot, [switch]$NoRestart, [switch]$SkipPanelRegistration, [ValidateSet('0.3.18','0.3.22','0.3.29','0.3.30','0.3.41','0.3.43','0.3.45','0.3.71','0.3.72','0.3.73','0.3.74','0.3.75','0.3.76','0.3.83','0.3.84','0.3.85','0.3.90','0.3.91','0.3.92','0.3.93','0.3.94','0.3.95','0.3.96','0.3.97')][string]$Version = '0.3.18')
$ErrorActionPreference = 'Stop'
$Target = [IO.Path]::GetFullPath($Target).TrimEnd('\')
$archive = Join-Path $PSScriptRoot ('Previous-Version-' + $Version + '.zip')
if (!(Test-Path -LiteralPath (Join-Path $Target 'AI Fill.8li') -PathType Leaf)) { throw 'Target is not an AI-Fill plugin folder.' }
if (!(Test-Path -LiteralPath $archive -PathType Leaf)) { throw 'Previous version archive is missing.' }
$recoveryRoot = Join-Path $env:LOCALAPPDATA 'PSAIFill\version-recovery'
$operation = Join-Path $recoveryRoot ([DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $operation -Force | Out-Null
$previous = Join-Path $operation 'previous'
Expand-Archive -LiteralPath $archive -DestinationPath $previous
$manifest = Get-Content -Encoding UTF8 -Raw -LiteralPath (Join-Path $previous 'manifest.json') | ConvertFrom-Json
$entries = @()
foreach ($entry in $manifest.PSObject.Properties) {
    $source = [IO.Path]::GetFullPath((Join-Path $previous ('plugin\' + $entry.Name)))
    $destination = [IO.Path]::GetFullPath((Join-Path $Target $entry.Name))
    if (!$source.StartsWith(($previous + '\plugin\'), [StringComparison]::OrdinalIgnoreCase) -or !$destination.StartsWith(($Target + '\'), [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid archive path.' }
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $entry.Value) { throw 'Previous version checksum failed.' }
    if ((Test-Path -LiteralPath $destination) -and !(Test-Path -LiteralPath $destination -PathType Leaf)) { throw 'A target file path is occupied by a directory.' }
    $entries += [PSCustomObject]@{ Name=$entry.Name; Source=$source; Destination=$destination; Hash=$entry.Value; Existed=(Test-Path -LiteralPath $destination -PathType Leaf) }
}
foreach ($required in @('AI Fill.8li','PSAIFill.exe','web/index.html')) {
    if (!($entries | Where-Object { $_.Name.Replace('\','/') -eq $required })) { throw ('Previous version manifest is incomplete: ' + $required) }
}
$oldNative = Join-Path $previous 'plugin\AI Fill.8li'
$native = Join-Path $Target 'AI Fill.8li'
if ((Get-Process Photoshop -ErrorAction SilentlyContinue) -and ((Get-FileHash -LiteralPath $oldNative).Hash -ne (Get-FileHash -LiteralPath $native).Hash)) {
    throw 'Save your work and close Photoshop before restoring this native plugin version.'
}
$snapshot = Join-Path $operation 'before-restore'
New-Item -ItemType Directory -Path $snapshot | Out-Null
foreach ($file in Get-ChildItem -LiteralPath $Target -File -Recurse -Force) {
    $relative = $file.FullName.Substring($Target.Length + 1)
    if ($relative -like 'Previous-Version-*.zip') { continue }
    $saved = Join-Path $snapshot $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $saved) -Force | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $saved -Force
}
$exe = Join-Path $Target 'PSAIFill.exe'
$running = @(Get-Process PSAIFill -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
$wasRunning = $running.Count -gt 0
$completed = $false
$panelTouched = $false
$installer = Join-Path ${env:CommonProgramFiles} 'Adobe\Adobe Desktop Common\RemoteComponents\UPI\UnifiedPluginInstallerAgent\UnifiedPluginInstallerAgent.exe'
$panelName = 'AI Fill ' + [char]0x5c5e + [char]0x6027
$applied = New-Object 'System.Collections.Generic.List[object]'
try {
    foreach ($process in $running) {
        Stop-Process -Id $process.Id -ErrorAction Stop
        if (!$process.WaitForExit(5000)) { throw 'AI Fill did not stop; plugin files were not changed.' }
    }
    foreach ($entry in $entries) {
        if ($entry.Existed -and (Get-FileHash -LiteralPath $entry.Destination).Hash -eq $entry.Hash) { continue }
        New-Item -ItemType Directory -Path (Split-Path -Parent $entry.Destination) -Force | Out-Null
        # Track before copying because Copy-Item can fail after truncating a file.
        $applied.Add($entry)
        Copy-Item -LiteralPath $entry.Source -Destination $entry.Destination -Force
        if ((Get-FileHash -LiteralPath $entry.Destination).Hash -ne $entry.Hash) { throw ('Restored file checksum failed: ' + $entry.Name) }
    }
    foreach ($entry in $entries) {
        if ((Get-FileHash -LiteralPath $entry.Destination).Hash -ne $entry.Hash) { throw ('Final restore checksum failed: ' + $entry.Name) }
    }
    if (!$SkipPanelRegistration) {
        if (Test-Path -LiteralPath $installer -PathType Leaf) {
            # Adobe rejects a downgrade until its newer registration is removed.
            $panelTouched = $true
            & $installer /remove $panelName | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Adobe could not remove the newer panel registration.' }
            & $installer /install (Join-Path $Target 'AI-Fill-Properties.ccx') | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Adobe could not register the restored panel.' }
        } else { Write-Warning 'Plugin files restored; Adobe panel registration must be retried when its installer is available.' }
    }
    $completed = $true
} catch {
    $originalError = $_.Exception.Message
    $recoveryErrors = @()
    for ($i = $applied.Count - 1; $i -ge 0; $i--) {
        $entry = $applied[$i]
        try {
            if ($entry.Existed) {
                $saved = Join-Path $snapshot $entry.Name
                Copy-Item -LiteralPath $saved -Destination $entry.Destination -Force
                if ((Get-FileHash -LiteralPath $saved).Hash -ne (Get-FileHash -LiteralPath $entry.Destination).Hash) { throw 'Recovery checksum failed.' }
            } elseif (Test-Path -LiteralPath $entry.Destination -PathType Leaf) {
                # Remove only an exact new file tracked by this operation, never a folder.
                Remove-Item -LiteralPath $entry.Destination -Force
            }
        } catch { $recoveryErrors += ($entry.Name + ': ' + $_.Exception.Message) }
    }
    if ($panelTouched -and (Test-Path -LiteralPath (Join-Path $snapshot 'AI-Fill-Properties.ccx') -PathType Leaf)) {
        try {
            & $installer /remove $panelName | Out-Null
            & $installer /install (Join-Path $snapshot 'AI-Fill-Properties.ccx') | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Previous panel registration could not be recovered.' }
        } catch { $recoveryErrors += $_.Exception.Message }
    }
    if ($recoveryErrors.Count) { throw ($originalError + ' Recovery needs attention: ' + ($recoveryErrors -join '; ') + ' Snapshot: ' + $snapshot) }
    throw ($originalError + ' Previous plugin files were recovered. Snapshot: ' + $snapshot)
} finally {
    if (!$NoRestart -and ($completed -or $wasRunning)) {
        $stillRunning = @(Get-Process PSAIFill -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
        if (!$stillRunning.Count) { Start-Process -FilePath $exe -WorkingDirectory $Target -WindowStyle Hidden }
    }
}
Write-Output ('Restored AI Fill ' + $Version + ' and its original pages. API settings, credentials, chats and generated images were preserved.')
Write-Output ('Safety snapshot: ' + $snapshot)
