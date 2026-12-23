# RECAST 1.2.18 · Windows x64

[使用说明](docs/RECAST.md) · [历史技术记录（不是当前安装指南）](docs/legacy-readme.md)

## 离线构建

从本目录运行，传入本地 Zig 与 WebView2 SDK 缓存目录，输出必须是新目录。默认使用电脑已有的 WebView2 Runtime。

```powershell
python -B scripts/build.py --deps D:/RECAST-sdk --destination D:/RECAST-build-cache/new-build
python -B tests/test_recast_128_standalone.py --package D:/RECAST-build-cache/new-build/RECAST
```

新增静态资源时同步更新 `scripts/release-assets.json`。当前使用独立完整包分发：只需将 `RECAST` 文件夹放入 Photoshop 的 `Plug-ins` 目录即可使用，无需安装任何外部 UXP / CCX 插件。

## 当前版本（1.2.18）

- **修复「RECAST 属性」面板卡死在「正在等待 PS 就绪…」**：焦点在主任务栏或回填刚完成时不再清空上下文缓存并死锁在等待态，属性面板立即可响应当前图层与方案列表。
- **部分方案失败时明确展示原因**：多张生成仅部分成功（如 `1/2`）时，在结果栏及未生成卡片提示中直接显示具体失败原因，不再静默只显示「未生成」。
- **统一内置模型显示名**：`gemini-nano-banana-2.1` 即使由旧配置带入也自动映射回友好名称 **`Banana 2.1`**。
- 包含 `1.2.15` 全部能力：未接入平台自动隐藏、保留内置 API 全部预设模型、兼容 `https://api.juaihub.cn` 裸域名、开启插件签名在线检查更新。
- **单一版本号统一**：`1.2.18`。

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
