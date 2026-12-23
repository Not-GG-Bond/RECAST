# RECAST 1.2.13 · Windows x64

[使用说明](docs/RECAST.md) · [历史技术记录（不是当前安装指南）](docs/legacy-readme.md)

## 离线构建

从本目录运行，传入本地 Zig 与 WebView2 SDK 缓存目录，输出必须是新目录。默认使用电脑已有的 WebView2 Runtime。

```powershell
python -B scripts/build.py --deps D:/RECAST-sdk --destination D:/RECAST-build-cache/new-build
python -B tests/test_recast_128_standalone.py --package D:/RECAST-build-cache/new-build/RECAST
```

新增静态资源时同步更新 `scripts/release-assets.json`。当前使用独立完整包分发：只需将 `RECAST` 文件夹放入 Photoshop 的 `Plug-ins` 目录即可使用，无需安装任何外部 UXP / CCX 插件。

## 当前版本（1.2.13）

- **画布内直接编辑 / Nano Banana 3 闭环打通**：
  - 解除智能编辑（就地编辑/移除/换品/识名/整图分层）必须先把主栏切回 `API · Banana 3` 的限制，只要配置了 Gemini API 密钥即可在任意渠道下直接调用；
  - 放开 `IdentifyObjects` 支持自定义 Gemini 代理域名识图，不再硬拦默认官方域名；
  - `Program.cs` 正式接通 `banana-native` 专项任务路由（`2K/4K/8K` 放大、精准蒙版、透明通道、主体提取、光栅/SVG 分层）；
  - `ObjectEdit.ApplyOutput` 升级为 `HighQualityBicubic` + `PixelOffsetMode.Half` + `TileFlipXY` 像素中心对齐，消除局部回填边缘发虚与 0.5px 偏移。
- **PS 复制按钮 → 飞书/微信预览修复**、**移动修复残边 & 产品偏色/Logo 保真强化**、**Flowith 自动免费优先 + 无免费自动付费**、**跨文档零切换 & 零吞输入回填**。
- **单一版本号统一**：`1.2.13`。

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
