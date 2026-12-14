# RECAST 首轮界面清单

源码入口和待验收场景，不代表已经通过。design/recast-flow 是离线原型。

|模块|入口|待验收|
|---|---|---|
|主栏|web/taskbar-layout.js、composer.css|长文本、输入法、撤销、光标、文档和裁剪草稿|
|胶囊|web/taskbar-resting.js、host/Program.cs|拖动、复制、生成、停止、恢复、DPI 与边界|
|参考图|web/reference-manager.js、reference-reorder.js、reference-mentions.js|堆叠、覆盖、排序、引用、删除、上限、预览|
|模型参数|web/select-controls.js、flowith-channel.js、designflow-channel.js|四区搜索、免费筛选、价格、独立滚动、数量尺寸比例联动|
|任务|web/app.js、host/Program.cs|裁剪、排队、等待、停止、超时、部分成功、回填失败|
|属性|uxp/panel.js、controller.js|停靠、空结果、批量、方案、重连|
|创作|web/chat.js、chat-references.js|历史、附件、技能、回复、停止、失败|
|设置|web/studio.js、updates.js、path-dialog.js|配置校验、保存失败、更新、路径、恢复|

胶囊复用 prompt、generate、cancel。resting-chat 实为扩图，resting-expand 实为复制。保留宿主 Prepare、ready、Committed 尺寸交接，统一鼠标和键盘提交逻辑。输入法和菜单操作不得被收缩打断。

任务绑定原文档，超时不重发，回填重试不重新生成。裁剪识别、自动确认与撤销需实机验证。接入前检查 materials.css、taskbar-glass.css、canvas-glass.js 覆盖关系。
