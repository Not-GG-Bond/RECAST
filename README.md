# RECAST 1.2.14 · Windows x64

[使用说明](docs/RECAST.md) · [历史技术记录（不是当前安装指南）](docs/legacy-readme.md)

## 离线构建

从本目录运行，传入本地 Zig 与 WebView2 SDK 缓存目录，输出必须是新目录。默认使用电脑已有的 WebView2 Runtime。

```powershell
python -B scripts/build.py --deps D:/RECAST-sdk --destination D:/RECAST-build-cache/new-build
python -B tests/test_recast_128_standalone.py --package D:/RECAST-build-cache/new-build/RECAST
```

新增静态资源时同步更新 `scripts/release-assets.json`。当前使用独立完整包分发：只需将 `RECAST` 文件夹放入 Photoshop 的 `Plug-ins` 目录即可使用，无需安装任何外部 UXP / CCX 插件。

## 当前版本（1.2.14）

- **修复新设备默认内置 API 体验问题**：
  - 未连接/未使用 Flowith 时，不再把 Flowith 网络检查错误覆盖到主状态栏，也不再在模型菜单左下角弹出「免费资格读取失败」，防止掩盖内置 API 的真实状态与报错；
  - 修复 `apiModelCatalog` 为空时「内置 API」列表只剩 1 个模型的问题，自动回退显示全部内置预设模型（Banana 2 / 2.1 / 3 / pro / Image 2.5 / 即梦）。
- **画布内直接编辑 / Nano Banana 3 闭环打通**、**PS 复制按钮 → 飞书预览修复**、**移动修复残边 & 产品偏色/Logo 保真**、**Flowith 自动免费优先 + 无免费自动付费**、**跨文档零切换 & 零吞输入回填**。
- **单一版本号统一**：`1.2.14`。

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
