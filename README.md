# RECAST 1.2.12 · Windows x64

[使用说明](docs/RECAST.md) · [历史技术记录（不是当前安装指南）](docs/legacy-readme.md)

## 离线构建

从本目录运行，传入本地 Zig 与 WebView2 SDK 缓存目录，输出必须是新目录。默认使用电脑已有的 WebView2 Runtime。

```powershell
python -B scripts/build.py --deps D:/RECAST-sdk --destination D:/RECAST-build-cache/new-build
python -B tests/test_recast_128_standalone.py --package D:/RECAST-build-cache/new-build/RECAST
```

新增静态资源时同步更新 `scripts/release-assets.json`。当前使用独立完整包分发：只需将 `RECAST` 文件夹放入 Photoshop 的 `Plug-ins` 目录即可使用，无需安装任何外部 UXP / CCX 插件。

## 当前版本（1.2.12）

- **PS 复制按钮 → 飞书/微信预览修复**：`CanvasClipboard` 的 `CF_DIB` 与 `CF_DIBV5` 改为标准 bottom-up（正高度）`BI_RGB` 32bpp BGRA（保留内嵌 ICC Profile 与完整无损 PNG/文件回退），解决飞书/Electron 客户端粘贴图片无法预览或倒置问题。
- **移动修复残边 & 产品偏色/Logo 保真强化**：`MoveRepairGeometry` 分离源位置 A（扩大清理外扩以彻底消除旧接触阴影与羽化残边）与目标位置 B（紧致融合）；同步强化移动修复与产品光影融合的固有色与 Logo 标识锁定。
- **Flowith 自动免费优先 + 无免费自动走付费**：有免费无限权益自动免费，无免费自动切换正常积分付费。
- **跨文档零切换 & 零吞输入回填**：在 B 文档修图期间零 COM 轮询、零瞬切、零遮屏，切回 A 瞬间零切换合并单次落位。
- **单一版本号统一**：`1.2.12`。

## 长期交付验收标准

每个发布版本都必须满足同一条跨电脑流程：

> 新电脑执行一条安装命令（或直接复制 `RECAST` 到 `Plug-ins`）→ 在 RECAST 中输入用户自己的 API 地址、密钥、协议和图片模型 → 保存后直接生成。

API 密钥不写入公开仓库，也不要求迁移旧电脑配置。安装器未显式传入 `-ReleaseTag` 时会自动选择公开 Release 的最新 Windows x64 完整包。

## 一键安装（Windows x64）

在 PowerShell 中直接执行（Photoshop 可以保持打开）：

```powershell
$p = Join-Path $env:TEMP 'recast-install.ps1'; iwr 'https://raw.githubusercontent.com/Not-GG-Bond/RECAST/main/install.ps1' -OutFile $p; powershell -NoProfile -ExecutionPolicy Bypass -File $p
```

安装器会自动下载最新 Release、识别 Photoshop 安装目录、备份旧版并校验文件。若 Photoshop 正在运行，安装器只关闭并重启 RECAST helper 来释放可替换文件，不会关闭 Photoshop；失败时会回滚并尝试恢复 helper。找不到 Photoshop 时可补充 `-PhotoshopRoot` 指向安装目录。
