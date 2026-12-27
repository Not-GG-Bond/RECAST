$ErrorActionPreference = 'Stop'

# Offline-only test: extracts Fail and Resolve-RecastInstallTarget from install.ps1
# via PowerShell AST without executing the installer, touching Photoshop, or writing disk.
$installPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'install.ps1'
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($installPath, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) {
    throw "install.ps1 parse errors: $($errors | ForEach-Object { $_.Message } | Out-String)"
}

foreach ($fnName in @('Fail', 'Resolve-RecastInstallTarget')) {
    $fnAst = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $fnName }, $true)
    if (-not $fnAst) { throw "Missing function $fnName in install.ps1" }
    Invoke-Expression $fnAst.Extent.Text
}

function Check([bool]$Condition, [string]$Label) {
    if (-not $Condition) { throw "FAIL: $Label" }
    Write-Host "PASS: $Label"
}

function Reject([scriptblock]$Work, [string]$ExpectedPattern, [string]$Label) {
    try {
        & $Work | Out-Null
    } catch {
        if ($_.Exception.Message -match $ExpectedPattern) {
            Write-Host "PASS: $Label"
            return
        }
        throw "FAIL: $Label (unexpected message: $($_.Exception.Message))"
    }
    throw "FAIL: $Label (did not throw)"
}

$ps2020 = 'C:\Adobe\Adobe Photoshop 2020'
$ps2026 = 'C:\Adobe\Adobe Photoshop 2026'

# 1. Explicit -InstallPath always wins
$r1 = Resolve-RecastInstallTarget -InstallPath 'D:\Custom\RECAST' -RunningRoots @($ps2020, $ps2026) -InstalledRoots @($ps2020, $ps2026)
Check ($r1.InstallPath -eq 'D:\Custom\RECAST' -and $r1.Source -eq 'explicit-install-path') 'explicit -InstallPath bypasses ambiguity'

# 2. Explicit -PhotoshopRoot with valid Photoshop.exe
$r2 = Resolve-RecastInstallTarget -PhotoshopRoot $ps2020 -HasPhotoshopExe { param($d) $d -eq $ps2020 }
Check ($r2.InstallPath -eq (Join-Path $ps2020 'Plug-ins\RECAST') -and $r2.Source -eq 'explicit-photoshop-root') 'explicit -PhotoshopRoot selects specified version'

# 3. Explicit -PhotoshopRoot without Photoshop.exe fails closed
Reject { Resolve-RecastInstallTarget -PhotoshopRoot 'C:\Invalid\PS' -HasPhotoshopExe { $false } } '找不到 Photoshop\.exe' 'invalid -PhotoshopRoot rejected'

# 4. Single running Photoshop wins even if multiple versions are installed on disk
$r4 = Resolve-RecastInstallTarget -RunningRoots @($ps2020) -InstalledRoots @($ps2020, $ps2026)
Check ($r4.InstallPath -eq (Join-Path $ps2020 'Plug-ins\RECAST') -and $r4.Source -eq 'unique-running') 'single running Photoshop selects its own root'

# 5. Multiple running Photoshop processes from different versions fail closed
Reject { Resolve-RecastInstallTarget -RunningRoots @($ps2020, $ps2026) } '(?s)多个不同版本的正在运行的 Photoshop.*-PhotoshopRoot' 'multiple running Photoshop versions refuse silent selection'

# 6. No running Photoshop + single installed version succeeds
$r6 = Resolve-RecastInstallTarget -RunningRoots @() -InstalledRoots @($ps2026)
Check ($r6.InstallPath -eq (Join-Path $ps2026 'Plug-ins\RECAST') -and $r6.Source -eq 'unique-installed') 'single installed Photoshop selected when none running'

# 7. No running Photoshop + multiple installed versions (PS 2020 + PS 2026) fails closed
Reject { Resolve-RecastInstallTarget -RunningRoots @() -InstalledRoots @($ps2020, $ps2026) } '(?s)多个已安装的 Photoshop 版本.*-PhotoshopRoot' 'multiple installed Photoshop versions refuse silent directory sort'

# 8. Neither running nor installed fails closed
Reject { Resolve-RecastInstallTarget -RunningRoots @() -InstalledRoots @() } '没有自动找到 Photoshop\.exe' 'no Photoshop found fails closed'

Write-Host 'ALL PASS: install.ps1 multi-version target selection guards verified offline'
