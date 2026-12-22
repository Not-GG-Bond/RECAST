# RECAST 1.2.7 · Windows x64

[使用说明](docs/RECAST.md) · [历史技术记录（不是当前安装指南）](docs/legacy-readme.md)

## 离线构建

从本目录运行，传入本地 Zig 与 WebView2 SDK 缓存目录，输出必须是新目录。默认使用电脑已有的 WebView2 Runtime。

```powershell
python -B scripts/build.py --deps D:/RECAST-sdk --destination D:/RECAST-build-cache/new-build
python -B tests/check_recast_package.py D:/RECAST-build-cache/new-build/RECAST-1.1.2-Windows-x64.zip
```

新增静态资源时同步更新 `scripts/release-assets.json`。当前使用完整包分发。在线更新源未配置；不能沿用旧产品的更新仓库。历史脚本和测试保留作参考，不应用于部署。

## 1.0.0 第一轮离线验收（2026-12-12）

在项目根目录运行以下命令，再按上方说明构建并检查默认完整包。包校验需要与构建时相同的源码及换行格式。

```powershell
python -B tests/check_recast_interactions.py
python -B tests/check_recast_stability.py --deps D:/RECAST-sdk --scratch D:/RECAST-build-cache
```

通过 23 组 JS 离线检查、39 项主程序检查、聊天计时器检查。默认包 120 个条目通过校验，web 和 properties 目录的 40 个 JS 文件通过语法检查。普通生成跳过图层路径遍历；引用当前图层仍在副本上隔离图层。选区、裁剪工具及图层行为以模拟环境验证。

本轮已发布 Windows x64 完整包 `v1.2.7-ref30`。安装器支持 Photoshop 保持运行：它只重启 RECAST helper，不会结束 Photoshop；真实渠道调用及计费仍按用户配置执行。

## 一键安装（Windows x64）

在 Codex 中直接执行（Photoshop 可以保持打开）：

```powershell
$d = Join-Path $env:TEMP ('RECAST-install-' + [guid]::NewGuid().ToString('N')); git clone --depth 1 --branch codex/recast-1.2.7-ref30 https://github.com/Not-GG-Bond/RECAST.git $d; powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $d 'install.ps1')
```

安装器会自动下载固定 Release、识别 Photoshop 安装目录、备份旧版并校验文件。若 Photoshop 正在运行，安装器只关闭并重启 RECAST helper 来释放可替换文件，不会关闭 Photoshop；失败时会回滚并尝试恢复 helper。找不到 Photoshop 时可补充 `-PhotoshopRoot` 指向安装目录。
