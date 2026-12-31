# TYPC v1.32.0 · AI 助手

## CAD 内对话

1. 在 AutoCAD 2016 x64 所在电脑上解压完整插件包。重启 CAD，NETLOAD 加载 TYPC_v1.32.0.dll，打开 DWG。输入 TYAI 或点「AI 助手 → AI 对话」。
2. 左上角选择 ChatGPT 或 WorkBuddy。切换助手、切换图纸或关闭窗口会结束本次窗口登录。切换助手会清空窗口内容。共用电脑时应分开 Windows 账号和浏览器配置，离开时关闭对话窗并退出浏览器及外部助手账号。
3. ChatGPT 需要已安装支持 App Server 临时登录和隔离工具的新版 Codex。插件从本机 OpenAI 安装目录或 PATH 查找 codex.exe，在后台启动，不用打开 Codex 窗口。点「登录」，在官方网页核对自己的账户后授权，返回 CAD 选择模型。无需 API Key。用量按登录的 ChatGPT 账号及方案计算。账号、模型可用范围以服务实际返回为准。
4. 先用文字提问。回车发送，Shift + 回车换行。快捷按钮只填入问题。点击「授权图纸」后，本次 ChatGPT 对话可调用下表六个工具，查询结果可能发送至模型。可问“当前空间哪些图块用得最多？”或“帮我打开批量打印”。启动工具要在 CAD 中确认。新对话、改变授权或模型会重置对话上下文。新对话不会单独撤销图纸授权。
5. 选择 WorkBuddy 后，按 [WorkBuddy 接入说明](WORKBUDDY.md) 配置。它使用腾讯本地助理，读取图纸需要外部 MCP 授权。
6. ChatGPT 子进程使用独立 CODEX_HOME 和仅驻留内存的登录凭据。退出窗口会终止该进程，并尝试清理会话临时目录。不会退出你的浏览器、Codex 桌面端或 WorkBuddy。安装包不包含账号和登录文件。无法确认凭据存储模式或工具隔离时会阻止对话。已验证的 Codex 版本为 0.180.0-alpha.5.1，隔离功能依赖实验接口。
7. ChatGPT 对话授权与 TYMCP 相互独立。开启 TYMCP 后，同一 Windows 用户下的本机 MCP 客户端都可能访问已授权图纸。关闭 AI 窗口不会关闭 TYMCP，请单独断开。

## 在外部 Codex 内调用 TYPC

1. 在运行 AutoCAD 的同一台 Windows 电脑、同一用户下安装并登录 Codex。首次使用须注册 TYPC.Mcp.exe。已经注册的机器可跳过注册，重新打开 Codex 会话使工具生效。
2. 重启 AutoCAD 2016 x64，停用先前版本，NETLOAD 加载 TYPC_v1.32.0.dll。打开目标 DWG，输入 TYMCP 或点击「AI 助手 → 连接 MCP」。确认授权。无需在 TYAICFG 填写任何密钥。
3. 保持该图纸处于活动状态，结束未完成的 CAD 命令。在 Codex 对话中说“用 typc_status 看当前图纸，再按数量列出前 10 个图块”。也可以说“帮我启动叠合板轮廓检查，检查完后汇总跨梁记录”。
4. 收到启动工具的请求时，在 CAD 中核对图名和命令，90 秒内确认或拒绝。图层、范围、输出路径等仍由你在 CAD 中指定。仅提交请求不会直接完成检查或打印。
5. 再次执行 TYMCP 确认断开，或关闭授权图纸。切到其他图纸时暂停访问。授权不随保存或跨会话延续，同一 Windows 用户同时只连接一张图纸。

## 在另一台电脑注册 Codex MCP

解压完整包到固定目录。用 PowerShell 在该目录执行以下命令，或在 Codex 的 MCP 设置里添加名为 typc 的本机标准输入输出服务，命令指向 TYPC.Mcp.exe 的绝对路径，不需要参数。保留旁边的 .exe.config 文件。无需双击运行 EXE。

```powershell
codex mcp add typc -- (Resolve-Path .\TYPC.Mcp.exe).Path
codex mcp get typc
```

如需移除本机注册，先断开图纸，再运行 `codex mcp remove typc`。更换安装路径后重新注册。未连接时，typc_status 返回 connected=false。图纸切换、CAD 忙碌时请先回到授权图纸并结束交互命令。

## 可调用的工具

| 名称 | 用途 |
| --- | --- |
| typc_status | 查询版本、当前 DWG 文件名、空间、单位、当前图层及最近一次启动请求的状态 |
| typc_layers | 查询图层名、开关、冻结、锁定和可打印状态 |
| typc_blocks | 按有效块名统计当前空间顶层 INSERT 引用，含外参，不展开阵列或嵌套，不能直接视为构件工程量 |
| typc_selection | 读取 CAD 预选对象的类型、图层、句柄及世界坐标包围盒，依次为最小 XYZ、最大 XYZ。无法读取范围时为空 |
| typc_reviews | 读取当前空间最近的梁宽和叠合板校审快照，含坐标和量取依据。未运行校审不代表合格 |
| typc_request_tool | 请求启动 DHBLK、LJJSDB、LJJSJG、PLDY、TZML、YZLT 或 TYAIREV，逐次确认 |

四个列表工具用 offset 和 limit 分页，默认 30 条，最多 100 条。nextOffset 为空表示已到末尾。工具不会读取任意磁盘路径，也不接受自由输入的 CAD 命令。

## 数据与权限

插件与 TYPC.Mcp.exe 通过本机 Windows 命名管道交换数据，限制为当前系统用户，不开放网络端口。同账户下的本地程序也可能访问已授权的图纸摘要。外部 MCP 服务本身不调用模型 API，不发送整个 DWG。工具返回的数据会进入 Codex 对话并可能由模型服务处理，使用前须确认项目允许。使用额度和费用由 Codex 登录方式及账户方案决定。

## 查看校审记录

先运行梁宽校审或 DHBLK。点击「校审记录」或输入 TYAIREV，切换校审批次，选中行查看量取依据、坐标和来源图层。句柄路径从外层图块到内部图元。

每个图纸空间在内存中按模块保留最近一次完成的批次。不写入 DWG，也不从旧标记恢复记录。关闭图纸后重开需重新检查。修改图形、清除标记或单点复核不会自动刷新该快照。

- 梁宽记录来自生成的校审结果项，来源图层为标注图层。未生成记录的测点不在列表里。待核项可能没有数值。
- 叠合板记录包括伸入超限和跨越支座，来源为被检查的轮廓。参考值是伸入限值，跨越项不套用限值。位置为图纸世界坐标，量取值以毫米显示。

## 模型设置

点击「模型设置」或输入 TYAICFG。OpenAI、DeepSeek、通义千问、自定义或内网各有一组本机预设。可填模型名称和基础地址，也可留空。基础地址支持 HTTPS 和本机回环 HTTP，不接受网址账号、查询参数或片段。保存不验证服务可用性。

配置为本机明文文件 %LOCALAPPDATA%\TYPC\models.prefs。请勿在名称或网址中填写任何密钥。没有密钥栏，也没有联网、上传或计费调用。

## 扩展接口

DrawingReader.Capture 读取图元类型、有效图层及图块句柄路径。ReviewEvidence 和 ReviewBatch 承载结构化结果，ReviewHistory 按模块更新。通过共享的 BeamEntityWalker 处理嵌套图块。IAssistantProvider 仅预留异步调用签名，参数是配置、已准备好的文本和取消令牌。这套预设与 MCP 独立。MCP 由 Codex 发起请求，插件在 CAD 主线程读取当前图纸。

构建时分别执行 `dotnet build CadDrawingNumber2016.csproj -c Release` 和 `dotnet build mcp/TYPC.Mcp.csproj -c Release`。断开 CAD 后可运行 `dotnet run --project mcp/tests/PipeChecks.csproj -- mcp/bin/Release/net47/TYPC.Mcp.exe` 测试模拟数据通信。