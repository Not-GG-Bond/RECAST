# Each device gets a revocable service credential. No Flowith login token is exported.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateSet('Create','Connect','Revoke')][string]$Action,
    [string]$Name,
    [string]$Endpoint,
    [string]$PairingFile,
    [string]$ClientId,
    [string]$PluginDirectory = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PluginDirectory 'RECAST.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Please set PluginDirectory to the installed RECAST folder.' }
if ($Action -eq 'Create' -and (-not $Name -or -not $Endpoint -or -not $PairingFile)) { throw 'Create requires Name, Endpoint and PairingFile.' }
if ($Action -eq 'Connect' -and -not $PairingFile) { throw 'Connect requires PairingFile.' }
if ($Action -eq 'Revoke' -and -not $ClientId) { throw 'Revoke requires ClientId.' }
if ($PairingFile) { $PairingFile = [IO.Path]::GetFullPath($PairingFile) }
$work = Join-Path ([IO.Path]::GetTempPath()) ('recast-client-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($work) | Out-Null
try {
    $request = Join-Path $work 'request.json'
    $result = Join-Path $work 'result.json'
    $payload = @{action=$Action; name=$Name; endpoint=$Endpoint; pairingFile=$PairingFile; clientId=$ClientId}
    [IO.File]::WriteAllText($request, ($payload | ConvertTo-Json -Compress), (New-Object Text.UTF8Encoding($false)))
    # These paths are generated locally; quotes are required for folders containing spaces.
    $arguments = @('--flowith-client-config', ('"' + $request + '"'), ('"' + $result + '"'))
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(20000)) { throw 'Configuration has not completed. Do not repeat Create until checking its result.' }
    if (-not (Test-Path -LiteralPath $result -PathType Leaf)) { throw 'Configuration did not return a result.' }
    $response = [IO.File]::ReadAllText($result) | ConvertFrom-Json
    if (-not $response.ok) { throw $response.error }
    $response.value
    if ($Action -eq 'Create') { Write-Warning 'The pairing file grants generation access. Transfer it privately, import once, then delete that transfer file. Revoke by ClientId on the service computer.' }
} finally {
    # Only generated filenames in our own unique temporary directory are removed.
    foreach ($file in @('request.json','result.json')) {
        $path = Join-Path $work $file
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }
    if ((Get-ChildItem -LiteralPath $work -Force | Measure-Object).Count -eq 0) { Remove-Item -LiteralPath $work }
}
