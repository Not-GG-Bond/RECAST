# Photoshop 独立 MCP

Windows 本地 stdio MCP，使用官方 Python MCP SDK 与 Photoshop 已有的 COM/ExtendScript 接口。独立于 AI Fill，不修改插件、不安装 Adobe 扩展、不启动第二个 PS、不监听网络端口。

当前安装：`D:\AI-Fill-tools\photoshop-mcp`。Codex 全局服务名：`photoshop`。

当前 MCP 版本 1.0.1。关闭测试文档除了核对编号和名称，还核对创建时的 Photoshop 进程及启动时间；PS 重启、进程编号复用或运行多个 PS 时拒绝关闭，避免把新会话里的作品误认成旧测试文档。不需要重启 PS。

已提供 13 个工具：连接状态、文档列表、文档/图层读取、新建文档、切换文档、新建图层、矩形选区、取消选区、指定像素层填色、图层属性、原尺寸 PNG 导出、高级脚本、关闭本进程新建的测试文档。

## 使用

先调用 `ps_list_documents`，后续操作传实际 `document_id` 和完全一致的 `expected_name`。写入会先核对目标，必要时激活目标文档，结束后恢复原活动文档。不要并行运行相互冲突的 PS 操作。

`ps_execute_script` 中 `doc` 是已核实的目标。默认不激活目标；需要 DOM 写入时明确传 `activate_target=true`。脚本体通过 `return` 返回可 JSON 序列化的数据。这个高级工具有实际写文件/改图能力，需按用户当前任务使用。

它仍受 Photoshop 的同步脚本和模态限制，不能保证执行时不切画布或用户能同时绘画。不能用 MCP 的脚本成功代替菜单、拖动、闪屏、连续输入等真实界面验收。

不自动重试调用；`unknown-do-not-retry` 表示可能已经执行，须先检查实际状态。普通脚本异常也可能已有部分修改。

配置查看：`codex mcp get photoshop`。新增服务需要客户端刷新 MCP 配置后才会列入工具；无需重启 Photoshop。当前执行对话也可经官方 MCP stdio 客户端调用同一已注册服务。

移除配置：`codex mcp remove photoshop`。不会卸载 AI Fill 或 Photoshop。

## 实测记录

`D:\AI-Fill-tools\photoshop-mcp\verification-20261212-r4`：

- `live-mcp-report.json`：真实 stdio MCP → COM → Photoshop 27.0.0，16 项检查通过。
- `pixel-check.json`：64×48 PNG，192 个红色目标像素与其余白色保护像素，3072 个 RGBA 像素全部匹配。
- `registered-connection.json`：实际 Codex 配置的启动命令握手、工具发现与 PS 连接通过。

原有两份文档 ID、名称、尺寸、图层、选区、历史 ID、保存状态保持一致；仅关闭本次 MCP 自建测试文档。此记录仅验 MCP 操作通道，不代表 AI Fill 回填或其他待办已验收。

1.0.1 的进程归属检查在 `ownership-review-20261212`：7 个离线场景，旧版 5 个失败、修后全部通过；另有一次真实 MCP 新建/关闭自建文档的 `live-ownership.json`。没有重启 PS，重启和编号复用场景使用替代进程边界验证。
