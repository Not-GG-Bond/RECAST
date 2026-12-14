# 属性功能目录即用：依赖审查与迁移边界

状态：后台源码核查，运行库选择器已接线，属性窗口尚未迁移；未操作 Photoshop、未安装。2026-12-11。

## 已查实的根因

- `host/Program.cs` 在任务栏初始化时调用 `SetupProperties()`。
- `host/PanelInstaller.cs` 查找 Adobe UnifiedPluginInstallerAgent，执行 `/install AI-Fill-Properties.ccx`，并检查 CommonProgramFiles 下的 Adobe UXP 注册记录。缺服务时明确要求安装 Creative Cloud。
- `scripts/Install-Properties.cmd` 同样依赖该服务。复制 CCX 到 AI-Fill 目录不等于 Photoshop 已加载它。
- `native/launcher.cpp` 是 Actions/PICA 启动器，只启动同目录 PSAIFill.exe，不负责 UXP 发现或注册。
- `properties-open` 通过 Photoshop 动态菜单 ID 打开已注册面板，没有目录即用的原生属性实现。

因此，当前完整产品并非仅复制 Plug-ins 目录即可工作。另一台机器的 -631 是外部注册依赖暴露，不应归咎用户复制错误。仅凭退出码不能推断其全部成因；本次 CC 登录提示来自用户实机反馈。

## 不能遗漏的功能

| 当前职责 | 真实实现 | 目录即用迁移方案 / 边界 |
| --- | --- | --- |
| 方案、分页、选中态、生成中保留旧方案 | uxp/panel.js、controller.js；宿主 PropertiesRequest、LayerProperties | 在 PSAIFill 内托管同一业务模型的属性 WebView，保留单一宿主事务与身份校验，不做第二套结果库 |
| 大预览、完整原图预览 | /v1/preview、VariantPreview | 复用宿主预览服务和已有图片，不调用 UXP、不再次生图 |
| 选中层对应方案、重命名/复制后识别 | FillCapture.ActiveLayerInfo、LayerProperties.Resolve/SameContext/Choose | 原生窗口经宿主直接派发；保留 doc/layer/file/comp 校验，忙时短锁、显示旧列表并重试；不依赖旧 UXP 缓存 |
| 方案写入、迟到结果保持用户选择 | PropertiesRequest、BatchLayer、propertiesChoices | 保留现有数据及写入规则；迁移窗口不能视为解决跨文档切换/同步占用 |
| PS 图层/历史变化通知 | UXP notification listeners | 新宿主需可释放的原生通知适配；最低实现可在属性可见且 PS 活动时有界刷新，忙时退避，选择前即时校验。自动跟随延迟与 COM 开销必须实测，不能后台无限轮询 |
| 可选画布材质采样 | uxp/canvas-material.js，/v1/material，web/canvas-glass.js | **更正：公开149正式 index.html 没有 canvas-glass.js，scripts/build.py 主动剥离该脚本。** UXP 中仍有采样代码，但不能据此称正式任务栏玻璃必然依赖它。本轮不启用未发布采样路径；保留实际正式界面，不扩大迁移范围 |
| Adobe 原生可停靠属性栏 | UXP panel entrypoint | 原生 WinForms/WebView 子窗或浮窗不能宣称等于 Adobe 停靠面板。现有 .8li 未实现受支持的停靠面板接口；未找到仅由本项目 Plug-ins 目录加载现有 UXP 的受支持路径 |

## 可实施路径

1. 在现有 PSAIFill 宿主增加同进程属性窗口，任务栏属性入口直接打开它；主题与设置同步，使用原结果及分页数据。复用已安装的 WebView2 运行方式，不增加另一个用户程序或账号登录。
2. 将属性 controller 的上下文/请求/渲染适配为宿主 WebMessage 派发，调用共享 PropertiesRequest。无需放宽本机 HTTP 来源校验，也不授予任意脚本执行。
3. 用隔离夹具核对空态、单张、多页、生成中选择、失效图层、忙锁恢复、全图预览、迟到响应及窗口关闭后的资源释放；随后在干净 PS 环境核对确实不调用 UPI、不依赖已注册 UXP。
4. 以实际发布 HTML 而非源 HTML 判断材质依赖。当前 ApplyAppearance 管理背景色、透明 WebView 与原生 Region，未发现其调用 DWM 模糊/材质接口；PhotoshopRedrawScope 的 DwmFlush 是写入保护链路，不是玻璃材质。不能把 CSS backdrop-filter 等同于已实现原生液态折射。此轮不额外开启 canvas-glass.js。
5. 全部职责迁移并通过后，才撤掉自动 UPI 注册及 CC 提示；已有用户 UXP 与结果数据不自动删除，避免破坏历史。

## 决策与验收边界

原生宿主方案可以移除 CC/UPI 注册前置，业务数据路径也已具备复用条件；但目前只是可实施设计，未完成代码及实机验证。

若必须同时保留 Adobe 原生停靠且严格只复制 Plug-ins 目录，本次源码没有已经验证的受支持实现，不能承诺现有 UXP 可以便携加载。原生浮窗可拖动/固定、吸附到工作区边缘不等于原生停靠，不可静默替代。

下一项最小后台实现是属性宿主/协议适配和隔离渲染，并核对运行时可重分发路径。先不实施私有注册、登录绕过、CEP 调试开关、开发者工具运行前置或新 PSD 写入器。不安装、不发布、不碰用户作品。

## 运行库事实

公开149含 WebView2 Core/WinForms 托管 DLL 与原生 Loader，这些不等于 Chromium Runtime；没有随包 Runtime。Flowith 已带 node.exe，不应写成缺少 Node。现三个 WebView 环境都以 null browserExecutableFolder 使用本机已装运行时；UDF 由 LocalAppData/PSAIFill 派生，默认没有写入 Plug-ins。须支持随包 Fixed Version Runtime 并实际包含可合法分发的运行时后，才可在干净电脑验收；单改查找路径不等于已携带依赖。

### 后台实施增量（与API review-r2分开）

新增 `host/WebViewRuntime.cs`，三个实际环境创建入口（任务栏、创作窗口、内嵌DES）统一调用它。优先选择安装目录 `WebView2Runtime` 中的固定运行时，检查真实浏览器EXE及WebView2版本探测；没有随包目录时兼容本机运行时，二者皆无则明确报依赖错误。已有但损坏的随包目录不静默借用开发机环境。数据目录继续由既有LocalAppData路径传入，规范化后拒绝安装目录及其子目录，保留中文/空格与相邻同前缀目录。

`python -X utf8 tests/run_webview_runtime_tests.py`：11 PASS，仅版本探测注入与临时目录检查；当前全host另行编译成功，日志 `test-results/portable-runtime-20261211/{resolver,full-host-compile}.log`。不启动浏览器或PS，不读取用户配置。

**仍未携带Runtime本体，也未在无运行时新电脑启动，因此不满足完整便携验收。** 当前增量没有改构建发布包或自动安装运行库，更未移除UXP。后续须落实官方可重分发Runtime资产/包内清单，并实际验证缺依赖电脑。属性原生停靠的限制也没有因这一helper消失。

API review-r2保持冻结；本增量在其后仅把Program的环境创建行改用helper（另两个创作环境同步），不能把r2里的Program哈希当成包含本增量的最终文件哈希。

### 运行库打包增量（独立于上述冻结快照）

`scripts/build.py` 现可显式接收 `--webview-runtime <官方Fixed Version解压目录> --webview-runtime-license <Runtime分发许可文件>`。先预检再构建；缺主体/资源、非x64、夹带浏览器profile、混入另一版本或源文件在预检后变化都会拒绝。完整ZIP包含原目录、独立许可及逐文件SHA256清单。未提供来源时若dist残留Runtime会拒绝，避免构建无意继承旧目录；相同来源字节可重复构建。此处不从本机已安装Edge复制Runtime，不联网下载，不替代维护者核实官方来源和分发许可。

签名更新脚本的旧白名单尚不能携带此Runtime，因此现在明确拒绝这类输入，避免自动剔除Runtime后仍发布不完整更新。没有改变签名门槛或上传资产。

`python -X utf8 -m unittest discover -s tests -p test_webview_runtime_package.py -v` 的合成PE/临时目录测试覆盖复制哈希、缺主体和资源、架构、profile泄漏、许可缺失、源变化、版本混杂与中文空格路径。合成文件不是实际浏览器。尚未取得/打包官方Runtime本体、未运行完整构建或启动新电脑；属性停靠/Adobe注册依赖亦仍未解决，不能据此称目录即用已完成。
