# Private Tailscale HTTPS gateway to the existing loopback-only broker.
# Default Check is read-only. Enable runs only after the owner installs/logs in
# to Tailscale. This script never enables Funnel, router forwarding or paid generation.
[CmdletBinding()]
param(
    [ValidateSet('Check','Plan','Enable','CreateClient')][string]$Action = 'Check',
    [string]$DeviceName,
    [string]$PairingFile,
    [string]$PluginDirectory = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
$brokerDirectory = Join-Path $env:LOCALAPPDATA 'RECAST\flowith-service-app'
$brokerExe = Join-Path $brokerDirectory 'RECAST.exe'
$tsCommand = Get-Command tailscale.exe -ErrorAction SilentlyContinue
$ts = if ($tsCommand) { $tsCommand.Source } else { Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe' }
$gatewayFile = Join-Path $env:LOCALAPPDATA 'RECAST\flowith-private-gateway.json'

function Get-PrivateNetworkState {
    if (-not (Test-Path -LiteralPath $ts -PathType Leaf)) {
        return [pscustomobject]@{ready=$false; step='install-tailscale'; install='https://tailscale.com/download/windows'; pluginRestartRequired=$false}
    }
    $raw = & $ts status --json 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Tailscale status failed. Start the Tailscale service; no configuration was changed.' }
    $state = ($raw -join "`n") | ConvertFrom-Json
    if ($state.BackendState -ne 'Running') {
        return [pscustomobject]@{ready=$false; step='login-tailscale'; state=$state.BackendState; flowithLoginRequired=$false}
    }
    $dns = ([string]$state.Self.DNSName).TrimEnd('.')
    if ($dns -notmatch '^[a-zA-Z0-9-]+\.[a-zA-Z0-9.-]+\.ts\.net$') {
        throw 'No valid private Tailscale DNS name. Enable MagicDNS in your own tailnet; no configuration was changed.'
    }
    return [pscustomobject]@{ready=$true; step='private-https'; endpoint=('https://' + $dns); flowithLoginRequired=$false}
}

function Read-ServeConfig {
    $raw = & $ts serve status --json 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect existing Tailscale Serve configuration. Nothing was replaced.' }
    return (($raw -join "`n") | ConvertFrom-Json)
}

function Test-OwnedGateway($config, [string]$endpoint) {
    # Conservative: accept only this script's saved mapping, the exact loopback
    # target and HTTPS host:443. Never overwrite an existing unrelated Serve site.
    if (-not (Test-Path -LiteralPath $gatewayFile -PathType Leaf)) { return $false }
    $saved = [IO.File]::ReadAllText($gatewayFile) | ConvertFrom-Json
    if ($saved.endpoint -ne $endpoint -or $saved.target -ne 'http://127.0.0.1:35869') { return $false }
    if ($config.AllowFunnel -and $config.AllowFunnel.PSObject.Properties.Count -gt 0) { return $false }
    $hostPort = ([Uri]$endpoint).Host + ':443'
    $webEntries = @($config.Web.PSObject.Properties)
    $tcpEntries = @($config.TCP.PSObject.Properties)
    if ($webEntries.Count -ne 1 -or $tcpEntries.Count -ne 1 -or $webEntries[0].Name -ne $hostPort -or $tcpEntries[0].Name -ne '443') { return $false }
    $handlers = @($webEntries[0].Value.Handlers.PSObject.Properties)
    return ($handlers.Count -eq 1 -and $handlers[0].Name -eq '/' -and $handlers[0].Value.Proxy -eq 'http://127.0.0.1:35869' -and $tcpEntries[0].Value.HTTPS -eq $true)
}

$network = Get-PrivateNetworkState
if ($Action -eq 'Check') { $network; return }
if ($Action -eq 'Plan') {
    [pscustomobject]@{
        network=$network
        install='Install the signed Windows client from https://tailscale.com/download/windows on both computers.'
        login='Join a private tailnet controlled by you. This is Tailscale login, not Flowith login.'
        gatewayCommand='tailscale serve --bg --https=443 http://127.0.0.1:35869'
        publicFunnel=$false
        routerChanges=$false
        newComputer='Install RECAST, join the same private tailnet, then import its own pairing file once.'
        unattended='This PC must be online and the current Windows user signed in; the broker uses that user protected credentials.'
    }
    return
}
if (-not $network.ready) { $network; throw 'Finish this step first. No gateway or account configuration was changed.' }
$serve = Read-ServeConfig
$hasConfig = (@($serve.PSObject.Properties | Where-Object { $_.Value -and (($_.Value | ConvertTo-Json -Depth 20 -Compress) -notin @('{}','[]','null')) }).Count -gt 0)
$owned = Test-OwnedGateway $serve $network.endpoint
if ($hasConfig -and -not $owned) { throw 'Existing Tailscale Serve/Funnel configuration is not owned by this setup. Stopped without overwriting it.' }

if ($Action -eq 'CreateClient') {
    if (-not $owned) { throw 'Enable and verify the private HTTPS gateway first.' }
    if (-not $DeviceName -or -not $PairingFile) { throw 'CreateClient requires DeviceName and PairingFile. Use one credential per computer.' }
    $pairTool = Join-Path $PluginDirectory 'Flowith-Service-Client.ps1'
    & $pairTool -Action Create -Name $DeviceName -Endpoint $network.endpoint -PairingFile $PairingFile -PluginDirectory $PluginDirectory
    return
}

if (-not (Test-Path -LiteralPath $brokerExe -PathType Leaf)) { throw 'The independent RECAST account service is not installed on this PC.' }
$serviceHealth = Join-Path $env:LOCALAPPDATA 'RECAST\flowith-service-health.json'
if (-not (Test-Path -LiteralPath $serviceHealth)) { throw 'Start the installed RECAST account service before enabling its gateway.' }
$service = [IO.File]::ReadAllText($serviceHealth) | ConvertFrom-Json
$brokerProcess = Get-Process -Id $service.pid -ErrorAction SilentlyContinue
if (-not $brokerProcess -or $brokerProcess.Path -ne $brokerExe -or $service.loopback -ne $true) { throw 'The loopback account service is not running; nothing was changed.' }

# HTTPS settings may require an owner confirmation in Tailscale's admin console.
# This script does not open a browser or change the tailnet's access policy.
& $ts serve --bg --https=443 http://127.0.0.1:35869
if ($LASTEXITCODE -ne 0) { throw 'Tailscale Serve was not enabled. Complete its HTTPS/Serve owner approval, then retry; no public fallback was created.' }
$gateway = @{endpoint=$network.endpoint; target='http://127.0.0.1:35869'; privateTailnetOnly=$true}
[IO.File]::WriteAllText($gatewayFile, ($gateway | ConvertTo-Json -Compress), (New-Object Text.UTF8Encoding($false)))
if (-not (Test-OwnedGateway (Read-ServeConfig) $network.endpoint)) { throw 'Gateway output does not match the expected private mapping. Do not export a pairing file yet.' }

# Autostart only this same user's standalone broker, independent of PS/DesignFlow.
$startup = [Environment]::GetFolderPath('Startup')
$linkPath = Join-Path $startup 'RECAST Flowith Service.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($linkPath)
$link.TargetPath = $brokerExe
$link.Arguments = '--flowith-service'
$link.WorkingDirectory = $brokerDirectory
$link.WindowStyle = 7
$link.Save()
[pscustomobject]@{enabled=$true; endpoint=$network.endpoint; privateTailnetOnly=$true; bearerAuthenticationRequired=$true; publicFunnel=$false; brokerStartsAtWindowsLogon=$true; remoteComputerVerified=$false}
