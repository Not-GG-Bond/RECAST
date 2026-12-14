# API 设置阻断：公开 0.3.149 后台核查

日期：2026-12-11。状态：下文保留公开包缺陷复现；共享源码修复及隔离验证已完成，未安装、未通过整体验收。

## 查实结果

本次用公开 ZIP `build/publish-0149-preview/AI-Fill-0.3.149-Windows-x64.zip` 解压出的正式页面，不是设计原型。SHA-256 为 `cb87467f65072178597cd0c35eba696760fdafdd6157ebe68a563eda426ff813`。隔离 WebView 在未切换的私有桌面运行，网络全部禁止，只提供虚构的配置与密钥；未启动或调用 Photoshop、UPI，没有读取用户配置或凭据。

1. **首次配置缺失 generationChannel 时，云端设置全部被禁用。** `flowith-channel.js open()` 把缺失渠道的选择器显示为 `api`，但 `apiInputs(settings.generationChannel === 'api')` 仍用缺失值判断，因此地址、Key、记住密钥、模型、协议均 disabled。字段实际可见且命中测试命中字段本身，鼠标点击无法获得输入焦点。`Program` 初始 settings 是空字典，`ModelCatalog.ApplyDefaults` 只补地址/模型/协议，不补 generationChannel；因此不能用宿主默认值排除该分支。
2. **已选其它渠道时也不能配置云端。** 分别以 Flowith 和 DES 为当前渠道，进入“模型与连接 → 云端直连”，同一组字段仍 disabled。连接详情只恢复卡片可见性，没有恢复编辑能力。配置某渠道与选择本次生成渠道被错误耦合。
3. **只解除 disabled 仍不能修好保存。** 用程序注入虚构地址仅为隔离保存路径，Flowith/DES 场景的 `app.js` 保存 payload 仍保留旧地址，因 `saveApi` 只在当前生成渠道为 API 时成立。宿主 `Program` 的 `saveApiCredentials` 同样只看生成渠道；只改前端会造成 Key 看似保存、宿主未接纳的风险。前端成功后无条件更新内存 Key，也必须一并审查。
4. **明确为 API 渠道时，本次未复现覆盖层/拖动截断输入。** 正式页面中，实际指针可聚焦地址框；Chromium 文本输入命令能写入地址和密码框。模拟宿主拒绝保存后，原草稿和设置界面保留可编辑；随后成功响应可关闭并重新显示已写入的内存值。这只验证了 WebView/事件与模拟桥接，没有验证生产加密落盘和 Windows 剪贴板粘贴。

## 与 -631 注册失败的关系

API 设置保存链路没有直接等待 UXP 注册，也不调用 API 生图。`SetupProperties` 是另行异步启动；这不能排除真实机器上的宿主卡死，但已证明即使完全没有 UPI 调用，输入禁用缺陷也能独立发生。截图中的“查看入口”停顿无法单独证明其具体阻塞点，更不能推断服务商异常。

属性目录即用问题独立记录于 `docs/0151-portable-properties-architecture.md`：现 UXP 安装确有 Adobe UPI/CC 注册前置，当前不满足全功能复制目录即用；不能通过修 API 输入就判完整安装成功。

## 修复应覆盖的共享边界

- 云端配置的可编辑性独立于当前生成渠道；缺失渠道按统一 API 默认解释。进入详情不暗中切换用户选中的模型或渠道。
- 保存明确处理云端字段、校验和凭据更新，不能以当前选中 Flowith/DES 为理由静默丢弃编辑；未编辑的凭据保持原样。协议应区分未修改 Key、明确清空与新 Key，成功后才更新前后端状态。
- 不复制设置节点/事件，不读取真实 Key 做诊断；保存失败保留草稿并恢复交互。实现后需检查重复点击、超时及桥接异常清理，不能仅加一个 enable 补丁。
- 属性迁移应复用宿主原结果模型/分页/身份校验，移除 CC 注册前置；浮动原生窗口不能冒充 Adobe 原生停靠。公开149已剥离 canvas-glass.js，不能把源目录中的未启用采样路径当作实际材质的 UXP 前置；本轮不启用新采样路径。

上述为最初审计时的状态；其后的实施结果见文末。

## 证据与边界

- 入口：`python -X utf8 tests/run_api_settings_audit.py`
- 原始日志：`test-results/api-settings-20261211/api-settings-runner/native.log`
- 包来源：`test-results/api-settings-20261211/provenance.json`
- 正式页面截图及 DOM：`test-results/api-settings-20261211/shipped-0149/AI-Fill/test-results/ios-preview/`，含 `missing-channel-cloud.png`、`flowith-cloud.png`、`designflow-cloud.png`、`api-cloud.png` 和各场景 `*-state.json`。
- 23 条观察断言符合当前行为，其中明确带 `REPRODUCED defect` 的是缺陷复现，不是修复通过。网络、UPI、PS 和真实 Key 均未接触。
- 未验证：另一台电脑的具体等待栈、真实 PS 宿主窗口/焦点、Windows Ctrl+V、真实设置/加密凭据保存重开、拒绝写盘后的生产恢复、无 CC 的完整功能。不能以此次模拟桥接读回代替这些验收。

审计阶段未改生产；后续按用户授权修改源码，运行版仍未改。

## 后续修复与定向验证

生产修改为 `host/ModelCatalog.cs`、`host/Program.cs`、新增 `host/ApiSettingsPersistence.cs`、`web/app.js`、`web/flowith-channel.js`。编辑某渠道的配置与本次生成渠道解耦；缺失渠道统一默认 API；保存所有 API 字段，凭据显式区分未改、新值和清空。保存成功才提交内存状态，失败保留输入并解除锁；重复保存被抑制。

凭据仍使用原 CurrentUser DPAPI 和 `credential.bin`。未改 Key 不重新加密；记住开关保留原语义。设置写入失败时恢复原密文字节。这是普通异常回滚，不是跨两个文件的断电原子事务。未修改用户真实配置或读取真实 Key。

- `python -X utf8 tests/run_api_settings_persistence_tests.py`：39 PASS，编译当前全部 host 文件，仅运行新 helper 的独立入口；虚拟临时配置，覆盖三渠道、加密读回、不改渠道、失败回滚、锁文件、记住开关、清空及校验。
- `python -X utf8 tests/run_api_settings_repair_ui.py`：52 PASS。当前源码复制到独立目录，按正式构建同样方式注入最终 interface/channel-picker/taskbar 资源；未切换的私有桌面运行。真实 WebView 指针聚焦及虚拟文本输入，桥接调用实际持久化 helper 在临时配置落盘。覆盖首次缺渠道、API/Flowith/DES、失败重试、延迟及重复保存、Esc/关闭保护、重开和页面重载、未改 Key 与清空。
- 日志：`test-results/api-settings-repair-20261211/persistence.log`、`api-settings-repair-runner/native.log`；截图与对应资源来源见 `ui-provenance.json`。
- UI 测试首次因测试程序集改名后 CLR 查找原名失败，补齐测试目录程序集名后运行通过；不是产品启动回归。不改公开149包、dist或安装目录。

仍需验收：实际运行宿主和另一台电脑，Windows Ctrl+V（CDP 文本输入不能替代），生产进程设置往返、真实 PS 窗口焦点，以及无 CC 环境的完整属性/玻璃/停靠与运行库。无真实服务请求、无生图、无 UPI、未安装。91 个针对性断言不代表整体验收通过。

## review-r2：无响应与迟到保存回执

复核发现原 request 对设置也等待12分钟；保存时表单 inert/关闭和Esc禁用会把丢失回包扩大为长时间锁死。现仅设置保存使用8秒等待，其它命令未改协议。超时文案明确“未确认，不代表失败”，恢复编辑、关闭与Esc；保留冻结提交，保存键临时变为“确认上次保存”。此时不会把当前新草稿当成上次提交重发。

新增 SettingsSaveReceipts：同一操作号在本宿主生命周期内最多执行一次保存，重复确认只返回原成功或失败回执；不缓存配置或Key。新一轮显式保存使用新操作号。前端按操作号接收迟到回执，更新已确认基线但保留正在编辑的字段，不突然关闭界面；旧操作回执不能完成另一操作。页面重载没有自动重提；宿主重启后收据不保留，因此本机制不是跨进程事务日志。

另按代码审查补上I/O异常边界：恢复旧密钥失败时保留原错误与恢复错误，明确存储状态需检查；临时文件清理失败不再掩盖原异常，也不把已成功提交反报失败。极端回滚失败仍可能使磁盘两文件不一致，本次未声称实现跨文件断电原子性。

- 持久化/回执定向检查 **45 PASS**（含原39项及6项收据/故障注入）；当前全部host源码编译通过。
- 正式注入资源的私有桌面WebView **59 PASS**（原52项及7项无响应/迟到回执）。实际等待8秒，不把缩短的测试timer当生产结果；覆盖已写盘但丢回包、确认不二次写盘、新草稿独立保存、9秒迟到成功保留新输入、完全无响应后Esc可关闭。
- 本轮第一次新增UI检查误用了旧夹具5秒就绪上限，早于产品8秒截止，因此超时；仅将该夹具等待上限调至15秒，未修改产品等待值，随后通过。
- 日志仍为 `test-results/api-settings-repair-20261211/persistence.log` 和 `api-settings-repair-runner/native.log`；迟到截图 `build/api-settings-repair-20261211/app/test-results/ios-preview/late-receipt-preserves-draft.png`。r1冻结包不改，新结果另存r2。

这是104条定向断言，不是PS实机或新电脑完整验收。宿主真的卡在同步I/O时不能承诺原生窗口立即响应；已验证的是WebView等待/解锁及实际helper的幂等持久化。未操作PS、未安装、未发布，目录即用及其它产品阻断仍未完成。
