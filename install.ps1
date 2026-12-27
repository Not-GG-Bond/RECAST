[CmdletBinding()]
param(
    [string]$PhotoshopRoot,
    [string]$InstallPath,
    [string]$ReleaseTag = ''
)

$ErrorActionPreference = 'Stop'

# Photoshop may remain open during an update. We only restart the RECAST helper
# process that owns the web UI; Photoshop itself is never stopped by this installer.
$Repo = 'Not-GG-Bond/RECAST'
$AssetName = $null
$ChecksumName = $null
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

function Get-RecastHostSnapshot([string]$Path) {
    $fullPath = [IO.Path]::GetFullPath($Path)
    $snapshots = @()
    foreach ($process in @(Get-Process -Name RECAST -ErrorAction SilentlyContinue)) {
        try {
            $processPath = [IO.Path]::GetFullPath($process.Path)
            if ($processPath -ne $fullPath) { continue }
            $commandLine = ''
            try {
                $cim = Get-CimInstance Win32_Process -Filter ("ProcessId={0}" -f $process.Id) -ErrorAction Stop
                $commandLine = [string]$cim.CommandLine
            } catch {
                $commandLine = [string]$process.Path
            }
            $snapshots += [pscustomobject]@{ Id = [int]$process.Id; CommandLine = $commandLine }
        } catch { }
    }
    return @($snapshots)
}

function Stop-RecastHost([object[]]$Hosts) {
    foreach ($host in @($Hosts)) {
        $process = Get-Process -Id $host.Id -ErrorAction SilentlyContinue
        if (-not $process) { continue }
        try {
            if ($process.MainWindowHandle -ne 0) { $null = $process.CloseMainWindow() }
            if (-not $process.WaitForExit(4000)) {
                Stop-Process -Id $process.Id -Force -ErrorAction Stop
                $process.WaitForExit(4000)
            }
        } catch {
            throw "无法安全停止 RECAST helper（PID $($host.Id)），为避免影响 Photoshop 已停止安装：$($_.Exception.Message)"
        }
        if (Get-Process -Id $host.Id -ErrorAction SilentlyContinue) {
            throw "RECAST helper（PID $($host.Id)）仍在运行，为避免影响 Photoshop 已停止安装。"
        }
    }
}

function Get-RecastArguments([string]$CommandLine, [string]$ExecutablePath) {
    if ([string]::IsNullOrWhiteSpace($CommandLine)) { return $null }
    $quoted = '"' + $ExecutablePath + '"'
    if ($CommandLine.StartsWith($quoted, [StringComparison]::OrdinalIgnoreCase)) {
        return $CommandLine.Substring($quoted.Length).Trim()
    }
    if ($CommandLine.StartsWith($ExecutablePath, [StringComparison]::OrdinalIgnoreCase)) {
        return $CommandLine.Substring($ExecutablePath.Length).Trim()
    }
    return $null
}

function Start-RecastHost([string]$ExecutablePath, [string]$ArgumentText, [string]$WorkingDirectory) {
    if (-not (Test-Path -LiteralPath $ExecutablePath)) { throw "找不到 RECAST helper：$ExecutablePath" }
    if ([string]::IsNullOrWhiteSpace($ArgumentText)) {
        Start-Process -FilePath $ExecutablePath -WorkingDirectory $WorkingDirectory -WindowStyle Hidden | Out-Null
    } else {
        Start-Process -FilePath $ExecutablePath -ArgumentList $ArgumentText -WorkingDirectory $WorkingDirectory -WindowStyle Hidden | Out-Null
    }
}

function Copy-RecastPayloadInPlace([string]$Source, [string]$Target) {
    $nativePending = $false
    foreach ($item in Get-ChildItem -LiteralPath $Source -Recurse -Force) {
        $relative = $item.FullName.Substring($Source.Length).TrimStart('\','/')
        $destination = Join-Path $Target $relative
        if ($item.PSIsContainer) {
            New-Item -ItemType Directory -Path $destination -Force | Out-Null
            continue
        }
        $parent = Split-Path -Parent $destination
        if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
        try {
            Copy-Item -LiteralPath $item.FullName -Destination $destination -Force
            if ($relative -eq 'RECAST.8li') {
                Remove-Item -LiteralPath (Join-Path $Target 'RECAST.8li.pending') -Force -ErrorAction SilentlyContinue
            }
        } catch {
            $pendingDestination = Join-Path (Join-Path $Target '.recast-pending') $relative
            $pendingParent = Split-Path -Parent $pendingDestination
            if (-not (Test-Path -LiteralPath $pendingParent)) { New-Item -ItemType Directory -Path $pendingParent -Force | Out-Null }
            $replacedByRename = $false
            try {
                if (Test-Path -LiteralPath $destination) { Move-Item -LiteralPath $destination -Destination $pendingDestination -Force -ErrorAction Stop }
                Copy-Item -LiteralPath $item.FullName -Destination $destination -Force -ErrorAction Stop
                $replacedByRename = $true
            } catch {
                Copy-Item -LiteralPath $item.FullName -Destination $pendingDestination -Force
            }
            if (-not $replacedByRename) { $nativePending = $true }
            if ($relative -eq 'RECAST.8li') {
                if ($replacedByRename) {
                    Write-Warning 'Photoshop 正在使用旧版 RECAST.8li；新版文件已原地替换，Photoshop 重启后会自动加载新版。'
                } else {
                    Write-Warning 'Photoshop 当前锁定 RECAST.8li；新版原生插件已暂存。下次 Photoshop 退出后再次运行安装命令即可完成原生插件替换。'
                }
            } elseif (-not $replacedByRename) {
                Write-Warning ("文件当前被占用，已暂存待替换：" + $relative)
            }
            continue
        }
    }
    $pendingRoot = Join-Path $Target '.recast-pending'
    if (Test-Path -LiteralPath $pendingRoot) {
        foreach ($pending in @(Get-ChildItem -LiteralPath $pendingRoot -Recurse -File -Force)) {
            $relativePending = $pending.FullName.Substring($pendingRoot.Length).TrimStart('\','/')
            $livePath = Join-Path $Target $relativePending
            if (Test-Path -LiteralPath $livePath) {
                try {
                    if ((Get-FileHash -LiteralPath $pending.FullName).Hash -eq (Get-FileHash -LiteralPath $livePath).Hash) {
                        Remove-Item -LiteralPath $pending.FullName -Force
                    }
                } catch { }
            }
        }
        Get-ChildItem -LiteralPath $pendingRoot -Recurse -Directory -Force -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | ForEach-Object {
            if (-not (Get-ChildItem -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }
        }
        if (-not (Get-ChildItem -LiteralPath $pendingRoot -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $pendingRoot -Force -ErrorAction SilentlyContinue }
    }
    return $nativePending
}

function Resolve-RecastInstallTarget {
    param(
        [string]$InstallPath,
        [string]$PhotoshopRoot,
        [string[]]$RunningRoots = @(),
        [string[]]$InstalledRoots = @(),
        [scriptblock]$HasPhotoshopExe = { param([string]$Dir) Test-Path -LiteralPath (Join-Path $Dir 'Photoshop.exe') }
    )
    if ($InstallPath) {
        return [pscustomobject]@{ InstallPath = $InstallPath; SelectedRoot = ''; Source = 'explicit-install-path' }
    }
    if ($PhotoshopRoot) {
        if (-not (& $HasPhotoshopExe $PhotoshopRoot)) { Fail "找不到 Photoshop.exe：$PhotoshopRoot" }
        return [pscustomobject]@{ InstallPath = (Join-Path $PhotoshopRoot 'Plug-ins\RECAST'); SelectedRoot = $PhotoshopRoot; Source = 'explicit-photoshop-root' }
    }
    $uniqueRunning = @($RunningRoots | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') } | Select-Object -Unique)
    if ($uniqueRunning.Count -gt 1) {
        Fail ("检测到多个不同版本的正在运行的 Photoshop，为避免装错版本已停止安装：`n - " + ($uniqueRunning -join "`n - ") + "`n请使用 -PhotoshopRoot `"目标Photoshop目录`" 明确指定安装位置。")
    }
    if ($uniqueRunning.Count -eq 1) {
        return [pscustomobject]@{ InstallPath = (Join-Path $uniqueRunning[0] 'Plug-ins\RECAST'); SelectedRoot = $uniqueRunning[0]; Source = 'unique-running' }
    }
    $uniqueInstalled = @($InstalledRoots | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') } | Select-Object -Unique)
    if ($uniqueInstalled.Count -gt 1) {
        Fail ("检测到多个已安装的 Photoshop 版本，为避免静默选错版本已停止安装：`n - " + ($uniqueInstalled -join "`n - ") + "`n请使用 -PhotoshopRoot `"目标Photoshop目录`" 明确指定安装位置。")
    }
    if ($uniqueInstalled.Count -eq 1) {
        return [pscustomobject]@{ InstallPath = (Join-Path $uniqueInstalled[0] 'Plug-ins\RECAST'); SelectedRoot = $uniqueInstalled[0]; Source = 'unique-installed' }
    }
    Fail '没有自动找到 Photoshop.exe。请使用 -PhotoshopRoot "Photoshop安装目录" 重新执行。'
}

if (-not $InstallPath -and -not $PhotoshopRoot) {
    $runningRoots = @(Get-Process -Name Photoshop -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            $path = [IO.Path]::GetFullPath($_.Path)
            if ([IO.Path]::GetFileName($path) -ieq 'Photoshop.exe') {
                [IO.Path]::GetDirectoryName($path)
            }
        } catch { }
    })
    $installedRoots = @()
    if ($runningRoots.Count -eq 0) {
        $roots = @(
            'C:\Program Files\Adobe',
            'C:\Program Files\Common Files\Adobe',
            'C:\RuanJian',
            'D:\Adobe',
            'D:\RuanJian'
        ) | Where-Object { Test-Path -LiteralPath $_ }
        $installedRoots = @(foreach ($root in $roots) {
            Get-ChildItem -LiteralPath $root -Filter Photoshop.exe -File -Recurse -ErrorAction SilentlyContinue | ForEach-Object { $_.DirectoryName }
        })
    }
    $resolvedTarget = Resolve-RecastInstallTarget -RunningRoots $runningRoots -InstalledRoots $installedRoots
    if ($resolvedTarget.Source -eq 'unique-running') {
        Write-Host "检测到唯一正在运行的 Photoshop，安装目标：$($resolvedTarget.SelectedRoot)" -ForegroundColor Cyan
    }
    $InstallPath = $resolvedTarget.InstallPath
} else {
    $resolvedTarget = Resolve-RecastInstallTarget -InstallPath $InstallPath -PhotoshopRoot $PhotoshopRoot
    $InstallPath = $resolvedTarget.InstallPath
}
$InstallPath = [IO.Path]::GetFullPath($InstallPath)
$parent = Split-Path -Parent $InstallPath
if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }

$temp = Join-Path ([IO.Path]::GetTempPath()) ('RECAST-install-' + [guid]::NewGuid().ToString('N'))
$extract = Join-Path $temp 'extract'
$backupRoot = Join-Path $env:LOCALAPPDATA ('RECAST\install-backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$hostRestarted = $false
try {
    New-Item -ItemType Directory -Path $temp -Force | Out-Null
    $releaseUri = if ([string]::IsNullOrWhiteSpace($ReleaseTag)) {
        "https://api.github.com/repos/$Repo/releases/latest"
    } else {
        "https://api.github.com/repos/$Repo/releases/tags/$ReleaseTag"
    }
    $release = Invoke-RestMethod -Uri $releaseUri -Headers $ApiHeaders
    if ([string]::IsNullOrWhiteSpace($AssetName)) {
        $asset = $release.assets | Where-Object { $_.name -match '^RECAST-[0-9]+\.[0-9]+\.[0-9]+-Windows-x64\.zip$' } | Sort-Object name -Descending | Select-Object -First 1
    } else {
        $asset = $release.assets | Where-Object { $_.name -eq $AssetName } | Select-Object -First 1
    }
    if (-not $asset) { Fail "GitHub Release $($release.tag_name) 中缺少 Windows x64 安装包。" }
    $AssetName = [string]$asset.name
    $ChecksumName = $AssetName + '.sha256'
    $zip = Join-Path $temp $AssetName
    DownloadAsset $asset $zip
    if ((Get-Item -LiteralPath $zip).Length -lt 1MB) { Fail '下载的安装包不完整。' }
    $checksumAsset = $release.assets | Where-Object { $_.name -eq $ChecksumName } | Select-Object -First 1
    if (-not $checksumAsset) { Fail "GitHub Release $($release.tag_name) 中缺少 $ChecksumName。" }
    $checksumPath = Join-Path $temp $ChecksumName
    DownloadAsset $checksumAsset $checksumPath
    $expected = ((Get-Content -LiteralPath $checksumPath -Raw) -split '\s+')[0].Trim().ToLowerInvariant()
    if ($expected -notmatch '^[0-9a-f]{64}$' -or (Sha256 $zip) -ne $expected) { Fail '安装包 SHA-256 校验失败，已停止安装。' }

    Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force
    $payload = Join-Path $extract 'RECAST'
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'RECAST.exe'))) { Fail '安装包结构无效：缺少 RECAST.exe。' }
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'RECAST.8li'))) { Fail '安装包结构无效：缺少 RECAST.8li。' }
    if (-not (Test-Path -LiteralPath (Join-Path $payload 'web\app.js'))) { Fail '安装包结构无效：缺少 Web 资源。' }

    $runningHosts = Get-RecastHostSnapshot (Join-Path $InstallPath 'RECAST.exe')
    $restartArguments = @($runningHosts | ForEach-Object {
        $argumentText = Get-RecastArguments $_.CommandLine (Join-Path $InstallPath 'RECAST.exe')
        if ($argumentText) { $argumentText }
    } | Select-Object -First 1)
    if ($runningHosts.Count -gt 0) {
        if ($restartArguments.Count -eq 0) {
            Fail '检测到正在运行的 RECAST helper，但无法读取其启动参数；为避免影响 Photoshop，已停止安装。'
        }
        Write-Host "检测到 $($runningHosts.Count) 个 RECAST helper；保持 Photoshop 运行，仅重启 RECAST helper 以完成热替换。" -ForegroundColor Yellow
        Stop-RecastHost $runningHosts
    }

    $nativePending = $false
    $renamedExisting = $false
    if (Test-Path -LiteralPath $InstallPath) {
        New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
        try {
            Move-Item -LiteralPath $InstallPath -Destination (Join-Path $backupRoot 'RECAST') -ErrorAction Stop
            $renamedExisting = $true
        } catch {
            Write-Warning 'Photoshop 仍锁定插件目录；改为原地逐文件替换，不关闭 Photoshop。'
            $backupCopy = Join-Path $backupRoot 'RECAST'
            Copy-Item -LiteralPath $InstallPath -Destination $backupCopy -Recurse -Force
        }
    }
    try {
        if ($renamedExisting) {
            Move-Item -LiteralPath $payload -Destination $InstallPath
        } else {
            $nativePending = [bool](Copy-RecastPayloadInPlace $payload $InstallPath)
        }
    } catch {
        if ($renamedExisting) {
            if (Test-Path -LiteralPath $InstallPath) { Remove-Item -LiteralPath $InstallPath -Recurse -Force }
            if (Test-Path -LiteralPath (Join-Path $backupRoot 'RECAST')) { Move-Item -LiteralPath (Join-Path $backupRoot 'RECAST') -Destination $InstallPath }
        }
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
    if ($nativePending) { Write-Warning '主程序与页面已完成热替换；被 Photoshop/WebView2 占用的文件已暂存到 .recast-pending，下次退出 Photoshop 后再次运行安装命令即可完成全部替换。' }
    if ($restartArguments.Count -gt 0) {
        $installedExe = Join-Path $InstallPath 'RECAST.exe'
        Start-RecastHost $installedExe $restartArguments[0] $InstallPath
        $hostRestarted = $true
        Write-Host 'RECAST helper 已在不关闭 Photoshop 的情况下重新启动。' -ForegroundColor Cyan
    } else {
        Write-Host '下一步：启动 Photoshop，从「文件 → 自动 → RECAST」打开。' -ForegroundColor Cyan
    }
} catch {
    if ($restartArguments.Count -gt 0 -and -not $hostRestarted) {
        $oldExe = Join-Path $InstallPath 'RECAST.exe'
        if (Test-Path -LiteralPath $oldExe) {
            try { Start-RecastHost $oldExe $restartArguments[0] $InstallPath } catch { $restoreError = $_.Exception.Message; Write-Warning ("安装失败后无法恢复 RECAST helper：" + $restoreError) }
        }
    }
    throw
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
