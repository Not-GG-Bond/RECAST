# 0.3.150：实际加载与剩余验收

## 实际完成

- 本机已安装并运行 0.3.150。安装记录：`test-results/install-0150-20261211-000051/install.json`。
- 属性组件实际加载 `generation-select-20261210`，不是仅完成注册。
- 在隔离 PS 文档中，用 16 个现成图片候选、同一共享 PSD 验证：模拟另一批网络生成忙碌时，点击第 5、16 个方案，属性预览与 PS 画布都正确更新。始终为 layerId=3、总图层数 2；没有调用生图渠道。
- 观察：`test-results/generation-properties-0150/profile/observations.jsonl`；真实截图：`test-results/generation-properties-0150/actual-PS-candidate16.png`。
- 测试已清理，正式宿主恢复运行。`restored.json` 记录 PS PID 20188、正式宿主 PID 54788、`personalFilesChanged=[]`。

## 有界技术探针及边界

- `test-results/night-20261210/nonactive-write-result.json`：UXP imaging.putPixels 可以按 documentID/layerID 向非活动文档的普通像素层写入，活动文档仍为 B。
- `nonactive-smartobject-result.json`：同样接口不能写智能对象，实际错误为 `target sheet is not a pixel sheet`。针对性 batchPlay 转智能对象操作未可靠作用到指定非活动文档，因此未接入产品。
- `nonactive-interactive-result.json`：interactive modal 中写入期间 B 仍为活动文档，但此次绘画输入发生在操作结束后，不能证明 B 可持续编辑。进度对话框也不能视为无感。
- 生产共享 PSD/智能对象更新仍主动切换文档；捕获、同步 COM 写入和截图保护层仍有阻塞边界。不能将上述普通像素层探针称为完整后台回填修复。

## 未通过项

- 生成启动黑帧：150 缩窄了遮屏范围，尚无有效连续实机视觉证据证明黑帧已消失。
- A 自动回填、B 持续编辑：尚未达到用户标准。不以恢复 B、截图遮挡、仅排队落盘替代。
- 其它任务栏闪屏、PS 同步占用：未作整体通过结论。
- 竹条结构接缝：旧补丁本身与源预览结构错位；缺少该次原始模型返回，尚未证明修复。未扩大羽化掩盖。
- 同批部分完成、后到结果保留选择、短锁恢复：本轮实际 PS 只验证了另一批生成期间已完成方案的跨页选择，其余仍为隔离证据。

## 本次工具阻塞

尝试启动已有 PixPin 录屏入口后进入截图选择浮层。Windows 控制工具不能枚举/接管 PixPin 的该浮层，向 PS 的输入也不能可靠取消它。已请求用户仅按 Esc 或右键关闭；期间不再向 PS 注入输入或运行写入脚本，不通过其它 UI 自动化绕过。没有终止 PixPin 进程。

150 冻结安装包与已发布 149 均保留，未覆盖，未发布稳定更新。本次整理未再修改生产代码或重复收费生成。
