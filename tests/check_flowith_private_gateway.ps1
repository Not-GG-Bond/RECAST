# Policy fixtures only. No Tailscale, network, UI, clipboard or real profile writes.
$ErrorActionPreference='Stop'
$source=Join-Path $PSScriptRoot '..\scripts\Flowith-Private-Network.ps1'
$errors=$null; $tokens=$null
$ast=[System.Management.Automation.Language.Parser]::ParseFile($source,[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw 'Gateway script parse failed' }
$fn=$ast.Find({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Test-OwnedGateway'},$true)
Invoke-Expression $fn.Extent.Text
$testDirectory=Join-Path ([IO.Path]::GetTempPath()) ('ai-fill-gateway-policy-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($testDirectory) | Out-Null
$gatewayFile=Join-Path $testDirectory 'gateway.json'
$endpoint='https://test-machine.private-tail.ts.net'
$json='{"TCP":{"443":{"HTTPS":true}},"Web":{"test-machine.private-tail.ts.net:443":{"Handlers":{"/":{"Proxy":"http://127.0.0.1:34869"}}}}}'
$checks=0
function Check($value,$message) { if (-not $value) { throw $message }; $script:checks++; Write-Output ('PASS '+$message) }
try {
    Check (-not (Test-OwnedGateway ($json | ConvertFrom-Json) $endpoint)) 'an unowned existing Serve mapping is not overwritten'
    @{endpoint=$endpoint; target='http://127.0.0.1:34869'} | ConvertTo-Json | Set-Content -LiteralPath $gatewayFile -Encoding UTF8
    Check (Test-OwnedGateway ($json | ConvertFrom-Json) $endpoint) 'exact saved private HTTPS mapping is accepted'
    Check (-not (Test-OwnedGateway ($json | ConvertFrom-Json) 'https://other-machine.private-tail.ts.net')) 'changed device DNS cannot silently reuse the old binding'
    $changed=$json.Replace('127.0.0.1:34869','127.0.0.1:9999') | ConvertFrom-Json
    Check (-not (Test-OwnedGateway $changed $endpoint)) 'another backend is protected from replacement'
    $public=$json | ConvertFrom-Json
    $public | Add-Member -NotePropertyName AllowFunnel -NotePropertyValue @{'test-machine.private-tail.ts.net:443'=$true}
    Check (-not (Test-OwnedGateway $public $endpoint)) 'public Funnel cannot be mistaken for the private gateway'
    $shared=$json | ConvertFrom-Json
    $shared.Web.'test-machine.private-tail.ts.net:443'.Handlers | Add-Member -NotePropertyName '/other' -NotePropertyValue @{Proxy='http://127.0.0.1:9999'}
    Check (-not (Test-OwnedGateway $shared $endpoint)) 'an additional existing site prevents takeover'
    Write-Output ('TOTAL '+$checks+' isolated gateway policy checks')
} finally {
    if (Test-Path -LiteralPath $gatewayFile) { Remove-Item -LiteralPath $gatewayFile }
    Remove-Item -LiteralPath $testDirectory
}
