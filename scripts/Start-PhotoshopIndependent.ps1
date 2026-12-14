# Start Photoshop through the existing Windows desktop shell so maintenance
# commands do not make Photoshop part of their process cleanup Job object.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$PhotoshopPath)
$ErrorActionPreference = 'Stop'
$resolved = (Resolve-Path -LiteralPath $PhotoshopPath).Path
if ([IO.Path]::GetFileName($resolved) -ine 'Photoshop.exe') { throw 'Expected Photoshop.exe.' }
if (Get-Process -Name Photoshop -ErrorAction SilentlyContinue) {
    Write-Output 'Photoshop is already running; no new instance was started.'
    return
}
$windows = $null
$desktop = $null
$view = $null
$shell = $null
try {
    # Use Explorer's live desktop, not a newly created Shell.Application.
    $openWindows = [Activator]::CreateInstance([type]::GetTypeFromCLSID([guid]'9BA05972-F6A8-11CF-A442-00A0C90A8F39'))
    try {
        $location = 0
        $root = 0
        $desktopHandle = 0
        $desktop = $openWindows.FindWindowSW([ref]$location, [ref]$root, 8, [ref]$desktopHandle, 1)
        $view = $desktop.Document
        $shell = $view.Application
        $shell.ShellExecute($resolved, '', [IO.Path]::GetDirectoryName($resolved), 'open', 1)
    } finally {
        if ($null -ne $openWindows) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($openWindows) }
    }
} finally {
    foreach ($instance in @($shell, $view, $desktop, $windows)) {
        if ($null -ne $instance) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($instance) }
    }
}
