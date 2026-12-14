param(
    [string]$PrivateKeyPath = "",
    [string]$ChannelPath = ""
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (-not $PrivateKeyPath) { $PrivateKeyPath = Join-Path $projectRoot 'build\update-signing-private.xml' }
if (-not $ChannelPath) { $ChannelPath = Join-Path $projectRoot 'updates\channel.json' }
$PrivateKeyPath = [IO.Path]::GetFullPath($PrivateKeyPath)
$ChannelPath = [IO.Path]::GetFullPath($ChannelPath)
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider 3072
$rsa.PersistKeyInCsp = $false
try {
    if (Test-Path -LiteralPath $PrivateKeyPath) {
        $rsa.FromXmlString([IO.File]::ReadAllText($PrivateKeyPath))
        if ($rsa.PublicOnly -or $rsa.KeySize -lt 2048) { throw 'An RSA private signing key of at least 2048 bits is required.' }
    }
    $publicKey = $rsa.ToXmlString($false)
    $repository = ''
    if (Test-Path -LiteralPath $ChannelPath) {
        $previous = [IO.File]::ReadAllText($ChannelPath) | ConvertFrom-Json
        if ($previous.publicKeyXml -and $previous.publicKeyXml -cne $publicKey) {
            throw 'The existing release public key does not match this private key. Refusing to rotate update trust.'
        }
        if ($previous.repository) { $repository = $previous.repository }
    }
    $utf8 = New-Object Text.UTF8Encoding $false
    if (-not (Test-Path -LiteralPath $PrivateKeyPath)) {
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($PrivateKeyPath)) | Out-Null
        [IO.File]::WriteAllText($PrivateKeyPath, $rsa.ToXmlString($true), $utf8)
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($ChannelPath)) | Out-Null
    $channel = @{ schema = 1; repository = $repository; publicKeyXml = $publicKey } | ConvertTo-Json
    [IO.File]::WriteAllText($ChannelPath, $channel + [Environment]::NewLine, $utf8)
    Write-Output 'Release signing key is ready; only the public key is stored in updates/channel.json.'
} finally { $rsa.Dispose() }
