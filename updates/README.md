# AI Fill 的 GitHub 更新源

本目录保存更新器源码和公开的更新源配置。`channel.json` 只包含仓库名和发行公钥；生成 API 密钥与 GitHub 登录信息不参与更新协议。

## 首次启用

1. 创建 GitHub 账号和一个公开仓库，例如 `你的用户名/ai-fill-releases`。中文显示名称与英文登录用户名分别设置。
2. 保存好 `build/update-signing-private.xml` 的离线备份。此私钥不进入插件、ZIP 或 GitHub；后续版本必须用同一私钥签名，才能被现有安装接受。
3. 构建发行包，运行 `python scripts/prepare_update.py --help` 查看签名发布准备命令。指定真实 `--repository`、`--tag` 和私钥路径，只在本地制作更新 ZIP、`AI-Fill-update.json` 与 `AI-Fill-update.json.sig`。
4. 在 GitHub 创建相应正式 Release，上传上述三个文件。保持签名清单中的 tag、ZIP 名称及地址与实际 Release 相同。预发布和草稿不会成为正式自动更新。
5. 各台电脑先手动放入 0.3.59 或更高版本的完整插件文件夹，再到「API 设置 → 软件更新」保存相同的 `owner/repo`。

尚未建立仓库或上传 Release 时，请保持来源为空。本次开发尚未验证真实 GitHub 发布与跨电脑下载，不能将本地模拟测试视作线上连通。

## 用户更新

默认每六小时检查一次并后台下载，也可手动检查或关闭自动检查、下载。下载完成后，由用户点击安装。正在生成、读取参考图、回填或回复聊天时暂不允许安装；草稿、模型设置和附图会先保存。

宿主与网页更新只需重载插件。原生 `.8li` 或 Adobe `.ccx` 属性组件变化时，先保存作品并关闭 Photoshop；更新器只等待退出，不替用户关闭 PS。目标目录不可写或文件被占用时显示失败并保留原程序。

成功安装会把上一版实际替换的文件备份到本机 `%LOCALAPPDATA%/PSAIFill/updates/backups`。「回退上一版」恢复这些程序文件；个人数据和新生成结果不受影响。

## 开发构建

首次执行 `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/create_update_key.ps1` 生成发行密钥。再次执行会使用现有私钥，若与已固定公钥不符则停止；不会静默更换信任密钥。

运行 `python scripts/build.py` 构建宿主、独立更新器及便携 ZIP。已有原生插件且本次没有修改时可加 `--reuse-native`，保持原生文件逐字节不变。每份发行使用 `host/BuildInfo.cs` 的统一版本号。`updates/AI-Fill-Updater.exe` 不引用主程序，可在主程序退出后替换文件。

在 GitHub 的认证、验证码或站点权限尚未完成时，发布工作保持未接通。本地发布准备工具不登录 GitHub，也不向网络提交文件。
