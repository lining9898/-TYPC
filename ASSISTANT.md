# TYPC v1.37.2 · AI 助手

## CAD 内对话

1. 在 AutoCAD 2016 x64 所在电脑上解压完整插件包。重启 CAD，NETLOAD 加载 TYPC_v1.37.2.dll，打开 DWG。输入 TYAI 或点「AI 助手 → AI 对话」。
2. 窗口顶部可切换「网页对话」和「智能助手」。两种模式共用平台选择器，登录状态、对话和图纸权限相互独立。

### 网页对话

在官网直接登录聊天，无需把 API Key 填入 TYPC。通义千问打开千问，腾讯混元打开腾讯元宝，智谱 GLM 打开智谱清言。网页版的模型、功能和费用由网站决定。若登录需要弹窗或网站拒绝内嵌浏览器，请点「浏览器打开」在系统浏览器中使用，登录状态不会自动同步。

网页模式使用 Microsoft Edge WebView2 运行时，不提供插件的查图或工具调用接口。切入时结束助手会话并撤销 TYAI 的图纸授权。不要主动上传保密文件。网页数据按网站保存在当前用户的 %LOCALAPPDATA%\TYPC\WebChat\Profiles 下，关闭窗口后可能仍保持网页登录。共用电脑时请先在各官网退出账号。

### 智能助手

1. 可选 DeepSeek、通义千问、豆包、Kimi、智谱 GLM、腾讯混元、OpenAI、Claude、Gemini 和 Grok。选 OpenAI 后可点「ChatGPT 登录」，通过本机 Codex 在浏览器登录，无需 API Key。退出登录会回到 API 模式，关闭窗口或切换平台也会结束本次账号会话。其他平台的「官网登录」会打开官方控制台，不会自动授权插件。所有平台均可在「接口设置」中点击「官网登录 / 获取密钥」，创建 API Key 后填入密钥栏，核对服务地址、模型和计费，再测试保存。切换平台或图纸会清空对话并撤销授权。
2. 默认自由聊天，可以闲聊、写作或提问，无需图纸授权。回车发送，Shift + 回车换行。快捷按钮只填入问题。点击「授权图纸」后可查询图纸。启动工具仍需在 CAD 中确认。新对话会清空上下文，保留已有授权。
3. TYAI 与外部 TYMCP 授权相互独立，关闭 AI 窗口不会断开外部 MCP。

## 在外部 Codex 内调用 TYPC

1. 在运行 AutoCAD 的同一台 Windows 电脑、同一用户下安装并登录 Codex。首次使用须注册 TYPC.Mcp.exe。已经注册的机器可跳过注册，重新打开 Codex 会话使工具生效。
2. 重启 AutoCAD 2016 x64，停用先前版本，NETLOAD 加载 TYPC_v1.37.2.dll。打开目标 DWG，输入 TYMCP 或点击「AI 助手 → 连接 MCP」。确认授权。无需在 TYAICFG 填写任何密钥。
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

输入 TYAICFG，或在 TYAI 选择平台后点击「接口设置」。核对地址，填入控制台提供的模型 ID 和 API Key。火山方舟可填接入点 ID。预设仅供起步，具体模型和额度以账号为准。测试连接发送“你好”，可能产生费用。保存并选用会重置当前对话和图纸授权。

接口须兼容 OpenAI Chat Completions，填写 HTTPS 基础地址或完整 /chat/completions 地址。本机回环 HTTP 可免密钥。模型和地址保存在 %LOCALAPPDATA%\TYPC\models.prefs，密钥按 Windows 当前用户、平台和地址加密。请只在密钥栏填写凭据。

发送时附带最近 8 轮问答。授权图纸后才会提供上述六个工具和请求结果，需模型支持函数调用。启动工具仍需 CAD 确认。停止等待无法撤销已提交的请求。切换平台会清除上下文和授权，清除密钥请在设置页勾选删除后保存。

## 扩展接口

DrawingReader.Capture 读取图元类型、有效图层及图块句柄路径。ReviewEvidence 和 ReviewBatch 承载结构化结果，ReviewHistory 按模块更新。通过共享的 BeamEntityWalker 处理嵌套图块。MCP 由 Codex 发起请求，插件在 CAD 主线程读取当前图纸。

构建时分别执行 `dotnet build CadDrawingNumber2016.csproj -c Release` 和 `dotnet build mcp/TYPC.Mcp.csproj -c Release`。断开 CAD 后可运行 `dotnet run --project mcp/tests/PipeChecks.csproj -- mcp/bin/Release/net47/TYPC.Mcp.exe` 测试模拟数据通信。