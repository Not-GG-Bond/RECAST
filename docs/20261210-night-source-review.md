# 2026-12-10 夜间增量源码审查

本轮在用户按 Esc 中止前台后，只执行源码修改、离线编译和隔离测试。没有继续访问 Photoshop、浏览器、COM 或 UXP，没有安装、重载、重启、提交生图或修改作品。已安装 0.3.149 保持原状；本包不是可安装版本，也不是整体验收通过记录。

## 已落实的最小修改

`host/FillCapture.cs`：

- 捕获保留 `RunSnapshot(script)` 对临时文档/通道操作的保护，去掉外层额外的 `PhotoshopRedrawScope`。脚本的 `finally` 已关闭副本、恢复源文档，随后 PSD 蒙版解析和 PNG/data URL 编码不再持有外层遮屏租约。
- `ReleaseCapturedSelection` 改用 `Run`，不为本来就要显示的取消选区申请截图遮罩。输入手势、文档 ID/名称、历史状态、选区存在性校验均保留；没有新增激活文档操作。
- `ValidateCreationVersion` 只验证图层身份与可见性，改用 `Run`；不切换图层、不申请截图遮罩。

这只修正已能从源码确认的多余遮屏边界，不足以证明生成前黑闪的根因已消除。`Run` 仍经过 Photoshop 脚本互斥门和同步 COM；原生浮动文档保护与焦点恢复逻辑未改。`RunSnapshot` 释放租约后遮屏仍受 160ms settle/25ms 定时器影响，释放租约不等于画面即时恢复。

## 定向检查

运行命令：

```text
python tests/run_selection_release_checks.py --out test-results/night-20261210/selection-release
python tests/run_capture_shield_checks.py
```

- 当前全宿主源码离线编译成功，未启动宿主。
- 选区生命周期 21 PASS；捕获等待/失败处理 10 PASS。
- 生产 `FillCapture` 搭配假 Photoshop 导出器的遮屏边界测试 9 PASS：一个导出保护租约、托管解析/编码不持租约、保留返回图片/蒙版、成功和失败清理、蒙版失败不继续取消选区、整图分支、只读版本验证不申请遮屏。
- 静态编排检查保留先成功读取图片/蒙版/预览再释放选区、各渠道联网前完成释放、同一次捕获不重做的约束；新增对三个保护边界的检查。

共 40 个带 PASS 的隔离断言；静态结构检查另列，不合并成实机通过数量。假导出器不执行 JSX，不验证 GPU、DWM、实际 PS 重绘、取消选区的真实视觉效果或跨文档并发。日志在 `test-results/night-20261210/{selection-release,capture-shield}`。旧冻结证据未覆盖。

## 跨文档无感回填：未解决

确认的现有生产路径：`FillCapture.Place` 和 `BatchLayer.ApplyShared` 主动设置 `app.activeDocument=doc`，最后恢复此前文档；共享 PSD 还可能 `app.open`。截图遮屏可以遮住切换过程，却不能证明 B 的输入持续可用。旧前后状态测试也不能证明中途无 ABAB 或无阻塞。

已保存的官方接口资料：`test-results/night-20261210/imaging-doc.txt` 与 `modal-doc.txt`。UXP `putPixels` 可用 documentID 指向非活动文档，但仅适用于像素图层；写入须处于全局 modal scope。它尚未证明可维持现有智能对象、单图层多方案、精确蒙版与 B 连续编辑的完整要求。没有据此把结果降成像素层，也没有用“等待用户回 A”替代目标。

中止前的 `.psjs` 调用探针未成功执行，未得到非活动文档写入/输入并行的实机结果。不能把失败的调用入口当成所有替代技术都不可行的结论。当前不再通过其他接口尝试 PS 操作。

恢复实机授权后的最小下一步：独立 A/B 测试文档，先验证官方 UXP 定位非活动文档的写入及 modal 时 B 输入行为，再决定是否能接入现有共享智能对象事务。同步记录活动文档中间状态、屏幕帧、输入结果和 A 实际载入结果；不能只比较前后状态，也不能以 shield 图像稳定判通过。

## 方案选择 UXP 部署：源码就绪，实机未验收

保留此前冻结包 `build/AI-Fill-properties-generation-source-review-20261210.zip`，SHA256 `18bb6c7a89fc5c9d58dadd4a9d7079681398805757cf112f36131fa218a675aa`；其 104 项独立证据本轮未重复执行。

新源码预期运行标识为 `generation-select-20261210`。开发目录 manifest 与 `PanelInstaller.PanelVersion` 仍为 0.3.145；不能直接拿它们去覆盖已运行组件，亦不能只更新宿主就宣布生成期间可点击。旧缓存 controller 的本地 busy 判断仍会阻止点击。

后续正式候选须统一递增属性组件版本、重打 CCX、比较包与注册目录文件、实际加载后核对 runtime 标识；再验证旧批生成时选方案、同批逐张完成、迟到结果保持已选方案、短写锁自动恢复。安装与真实加载应分别记录。当前没有修改版本号、生成新 CCX 或触发注册。

## 仍未通过的项目

- 生成启动黑帧、已有菜单/收起闪屏：缺本轮实机连续帧与阶段关联证据。
- A 后台回填且 B 持续编辑：当前 activeDocument/COM 实现不满足，替代完整链路尚未证实。
- PS 写入占用：COM 和 modal 边界仍在，去除多余租约不能承诺无阻塞。
- 竹条接缝：现存旧补丁自身与源预览结构错位，旧 raw 缺失；本轮未改合成、羽化或几何，不能声称修复。
- 新属性选择运行时：未安装/加载/实机验证。

没有引入 a*/5500K、模型/费用、UI 布局或其它无关变更。需要恢复前台测试后才能继续上述真实链路验收；本轮不请求重复授权。
