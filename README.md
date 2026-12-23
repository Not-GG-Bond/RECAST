# RECAST 1.3.4 · Windows x64

[使用说明](docs/RECAST.md) · [历史技术记录（不是当前安装指南）](docs/legacy-readme.md)

## 离线构建

从本目录运行，传入本地 Zig 与 WebView2 SDK 缓存目录，输出必须是新目录。默认使用电脑已有的 WebView2 Runtime。

```powershell
python -B scripts/build.py --deps D:/RECAST-sdk --destination D:/RECAST-build-cache/new-build
python -B tests/test_recast_128_standalone.py --package D:/RECAST-build-cache/new-build/RECAST
```

新增静态资源时同步更新 `scripts/release-assets.json`。当前使用独立完整包分发：只需将 `RECAST` 文件夹放入 Photoshop 的 `Plug-ins` 目录即可使用，无需安装任何外部 UXP / CCX 插件。

## 当前版本（1.3.4）

- **阶段二 UI 与交互全面打磨**：
  - **属性面板全面进化**：新增「按住对比原图」（带「原图」角标 0ms 瞬切）、「一键复用提示词」回填任务栏输入框，统一收口为紧凑优雅的流式操作条。
  - **任务栏透明分段耗时 + 4K 防误触**：自动拆分显示「读图 / 云端 / 合成 / 载入」各阶段真实耗时；选 `4K × 3~4 张` 时显示琥珀色高耗轻提示。
  - **设置页「线路测速」+「今日用量统计」**：API 设置支持一键测速（毫秒级延迟与极速/正常/偏慢评级），平台总览显示今日/近 7 天/累计及 4K 出图统计。
  - **全局滚轴与视觉精修**：统一暗/亮双主题极细半透明滚动条与卡片呼吸留白。
- **包含 1.3.3 全部阶段一升级**（自适应语境裁剪、原生可编辑 PS 羽化图层蒙版、16-bit/CMYK 色彩保护、属性面板一键升 4K）。
- **单一版本号统一**：`1.3.4`。

- **阶段一核心生产力升级**：
  - **局部选区自适应语境裁剪上传**：小/中选区自动携带 128~512px 周围环境语境（且保底 512px 帧），1536px 内跳过冗余裁片，局部细节更清晰且提速。
  - **原生可编辑 PS 羽化图层蒙版**：局部选区生成结果自动挂载真实可编辑 PS 图层蒙版（单步撤销），黑画笔无损擦回原图、白画笔可刷出选区外多生成的无缝像素。
  - **16-bit / CMYK / 广色域色彩保护**：32 位 HDR 友好拦截、全色彩模式安全转 sRGB、共享 PSD 多路径 sRGB ICC 嵌入兜底。
  - **属性面板一键升 4K 精修**：选中非 4K 方案可直接一键升 4K 超清精修并原位回填（自动继承原图层蒙版）。
- **单一版本号统一**：`1.3.3`。

- **修复「RECAST 属性」面板卡死在「正在等待 PS 就绪…」**：焦点在主任务栏或回填刚完成时不再清空上下文缓存并死锁在等待态，属性面板立即可响应当前图层与方案列表。
- **部分方案失败时明确展示原因**：多张生成仅部分成功（如 `1/2`）时，在结果栏及未生成卡片提示中直接显示具体失败原因，不再静默只显示「未生成」。
- **统一内置模型显示名**：`gemini-nano-banana-2.1` 即使由旧配置带入也自动映射回友好名称 **`Banana 2.1`**。
- 包含 `1.2.15` 全部能力：未接入平台自动隐藏、保留内置 API 全部预设模型、兼容 `https://api.juaihub.cn` 裸域名、开启插件签名在线检查更新。
- **单一版本号统一**：`1.3.2`。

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
