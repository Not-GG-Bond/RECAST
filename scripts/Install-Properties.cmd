@echo off
chcp 65001 >nul
set "RECAST_UPI=%CommonProgramFiles%\Adobe\Adobe Desktop Common\RemoteComponents\UPI\UnifiedPluginInstallerAgent\UnifiedPluginInstallerAgent.exe"
if not exist "%RECAST_UPI%" (
  echo 此电脑缺少 Adobe 插件安装服务。请安装 Adobe Creative Cloud 后再运行。
  pause
  exit /b 1
)
setlocal
set "RECAST_CCX=%~dp0RECAST-Properties.ccx"
rem UPI resolves the user profile relative to the current drive.
pushd "%APPDATA%" || exit /b 1
"%RECAST_UPI%" /install "%RECAST_CCX%"
popd
rem UPI can report exit code 0 even for a failed registration.
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression.FileSystem; $zip=[IO.Compression.ZipFile]::OpenRead($env:RECAST_CCX); try{$reader=[IO.StreamReader]::new($zip.GetEntry('manifest.json').Open()); $manifest=ConvertFrom-Json -InputObject $reader.ReadToEnd(); $reader.Dispose()}finally{$zip.Dispose()}; $info=Get-Content -LiteralPath (Join-Path $env:CommonProgramFiles 'Adobe\UXP\PluginsInfo\v1\PS.json') -Raw -Encoding UTF8 | ConvertFrom-Json; if(!($info.plugins | Where-Object {$_.pluginId -eq $manifest.id -and $_.versionString -eq $manifest.version -and $_.status -eq 'enabled'})){exit 1}"
if errorlevel 1 (
  echo 注册未完成，请查看上方 Adobe 返回信息。
  pause
  exit /b 1
)
echo 属性面板已注册。请在 Photoshop 的「增效工具」菜单打开「RECAST 属性」。
echo 如果菜单未刷新，请保存作品后重启 Photoshop，无需开发工具。
pause
