[CmdletBinding()]
param(
    [string]$PhotoshopRoot,
    [string]$InstallPath,
    [string]$ReleaseTag = 'v1.2.6-ref30'
)

$ErrorActionPreference = 'Stop'
$Repo = 'Not-GG-Bond/RECAST'
$AssetName = 'RECAST-1.2.6-reference-limit-fix-Windows-x64.zip'
$ChecksumName = $AssetName + '.sha256'
function Get-GitHubHeaders {
    $headers = @{ 'User-Agent' = 'RECAST-installer'; Accept = 'application/vnd.github+json' }
    try {
        $credentialText = "protocol=https`nhost=github.com`n`n" | git -c credential.interactive=never credential fill 2>$null
        $values = @{}
        foreach ($line in ($credentialText -split "`n")) {
            if ($line -match '^(?<key>[^=]+)=(?<value>.*)$') { $values[$Matches.key] = $Matches.value.TrimEnd("`r") }
        }
        if ($values.username -and $values.password) {
            $basic = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("$($values.username):$($values.password)"))
            $headers.Authorization = "Basic $basic"
        }
    } catch { }
    return $headers
}
$ApiHeaders = Get-GitHubHeaders

function Fail([string]$Message) { throw $Message }
function DownloadAsset($Asset, [string]$Path) {
    $downloadHeaders = @{} + $ApiHeaders
    $downloadHeaders.Accept = 'application/octet-stream'
    Invoke-WebRequest -Uri $Asset.url -Headers $downloadHeaders -OutFile $Path
}
function Sha256([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

if ($env:OS -ne 'Windows_NT') { Fail 'RECAST 当前只支持 Windows x64。' }
$ps = Get-Process -Name Photoshop -ErrorAction SilentlyContinue
if ($ps) {
    Fail '检测到 Photoshop 正在运行。请先保存并退出 Photoshop，再重新执行安装指令；安装器不会强制关闭 Photoshop。'
}

if (-not $InstallPath) {
    if ($PhotoshopRoot) {
        $candidate = Join-Path $PhotoshopRoot 'Plug-ins\RECAST'
        if (-not (Test-Path -LiteralPath (Join-Path $PhotoshopRoot 'Photoshop.exe'))) { Fail "找不到 Photoshop.exe：$PhotoshopRoot" }
        $InstallPath = $candidate
    } else {
        $roots = @(
            'C:\Program Files\Adobe',
            'C:\Program Files\Common Files\Adobe',
            'C:\RuanJian',
            'D:\Adobe',
            'D:\RuanJian'
        ) | Where-Object { Test-Path -LiteralPath $_ }
        $found = foreach ($root in $roots) {
            Get-ChildItem -LiteralPath $root -Filter Photoshop.exe -File -Recurse -ErrorAction SilentlyContinue
        }
        $exe = $found | Sort-Object FullName -Descending | Select-Object -First 1
        if (-not $exe) { Fail '没有自动找到 Photoshop.exe。请使用 -PhotoshopRoot "Photoshop安装目录" 重新执行。' }
        $InstallPath = Join-Path $exe.DirectoryName 'Plug-ins\RECAST'
    }
}
$InstallPath = [IO.Path]::GetFullPath($InstallPath)
$parent = Split-Path -Parent $InstallPath
if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }

$temp = Join-Path ([IO.Path]::GetTempPath()) ('RECAST-install-' + [guid]::NewGuid().ToString('N'))
$zip = Join-Path $temp $AssetName
$extract = Join-Path $temp 'extract'
$backupRoot = Join-Path $env:LOCALAPPDATA ('RECAST\install-backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
try {
    New-Item -ItemType Directory -Path $temp -Force | Out-Null
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/tags/$ReleaseTag" -Headers $ApiHeaders
    $asset = $release.assets | Where-Object { $_.name -eq $AssetName } | Select-Object -First 1
    if (-not $asset) { Fail "GitHub Release $ReleaseTag 中缺少 $AssetName。" }
    DownloadAsset $asset $zip
    if ((Get-Item -LiteralPath $zip).Length -lt 1MB) { Fail '下载的安装包不完整。' }
    $checksumAsset = $release.assets | Where-Object { $_.name -eq $ChecksumName } | Select-Object -First 1
    if (-not $checksumAsset) { Fail "GitHub Release $ReleaseTag 中缺少 $ChecksumName。" }
    $checksumPath = Join-Path $temp $ChecksumName
    DownloadAsset $checksumAsset $checksumPath
    $expected = ((Get-Content -LiteralPath $checksumPath -Raw) -split '\s+')[0].Trim().ToLowerInvariant()
    if ($expected -notmatch '^[0-9a-f]{64}$' -or (Sha256 $zip) -ne $expected) { Fail '安装包 SHA-256 校验失败，已停止安装。' }

    Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force
    $payload = Join-Path $extract 'RECAST'
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'RECAST.exe'))) { Fail '安装包结构无效：缺少 RECAST.exe。' }
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'RECAST.8li'))) { Fail '安装包结构无效：缺少 RECAST.8li。' }
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'web\app.js'))) { Fail '安装包结构无效：缺少 Web 资源。' }

    if (Test-Path -LiteralPath $InstallPath) {
        New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
        Move-Item -LiteralPath $InstallPath -Destination (Join-Path $backupRoot 'RECAST')
    }
    try {
        Move-Item -LiteralPath $payload -Destination $InstallPath
    } catch {
        if (Test-Path -LiteralPath $InstallPath) { Remove-Item -LiteralPath $InstallPath -Recurse -Force }
        if (Test-Path -LiteralPath (Join-Path $backupRoot 'RECAST')) { Move-Item -LiteralPath (Join-Path $backupRoot 'RECAST') -Destination $InstallPath }
        throw
    }

    $installedExe = Join-Path $InstallPath 'RECAST.exe'
    if (-not (Test-Path -LiteralPath $installedExe) -or -not (Test-Path -LiteralPath (Join-Path $InstallPath 'RECAST.8li'))) { Fail '安装校验失败：核心文件缺失。' }

    $upi = @(
        (Join-Path ${env:CommonProgramFiles} 'Adobe\Adobe Desktop Common\RemoteComponents\UPI\UnifiedPluginInstallerAgent\UnifiedPluginInstallerAgent.exe'),
        (Join-Path ${env:CommonProgramFiles(x86)} 'Adobe\Adobe Desktop Common\RemoteComponents\UPI\UnifiedPluginInstallerAgent\UnifiedPluginInstallerAgent.exe')
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    $ccx = Join-Path $InstallPath 'RECAST-Properties.ccx'
    if ($upi -and (Test-Path -LiteralPath $ccx)) {
        $p = Start-Process -FilePath $upi -ArgumentList @('/install', $ccx) -WorkingDirectory $env:APPDATA -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -ne 0) { Write-Warning "RECAST 属性面板注册返回 $($p.ExitCode)，主插件已安装。" }
    } else {
        Write-Warning '未找到 Adobe 插件安装服务，已跳过可选的 RECAST 属性面板注册。主插件仍已安装。'
    }
    Write-Host "RECAST 已安装到：$InstallPath" -ForegroundColor Green
    if (Test-Path -LiteralPath (Join-Path $backupRoot 'RECAST')) { Write-Host "旧版本备份：$(Join-Path $backupRoot 'RECAST')" }
    Write-Host '下一步：启动 Photoshop，从「文件 → 自动 → RECAST」打开。' -ForegroundColor Cyan
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
