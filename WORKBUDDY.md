# TYPC · WorkBuddy 接入

## 在 WorkBuddy 中使用 TYPC

此方向只需本机 MCP，不用开发者应用，也不用登录 ChatGPT。

1. 在装有 AutoCAD 2016 x64 和 WorkBuddy 的电脑上，把完整 TYPC 插件包解压到固定目录。保留 TYPC.Mcp.exe 和 TYPC.Mcp.exe.config。重启 CAD 后用 NETLOAD 加载 TYPC_v1.32.0.dll。
2. 首次输入 TYWB 或点「AI 助手 → WorkBuddy」。核对路径并确认后，插件把 typc 服务登记到当前用户的 ~/.workbuddy/mcp.json。已有同名不同路径时停止写入，需在 WorkBuddy 中检查旧配置。只登记命令和空参数，不写入登录凭据。
3. 在 WorkBuddy 的「插件 → MCP 服务器」检查 typc 状态。必要时重启 WorkBuddy。切换安装目录时更新命令路径。若使用项目级配置，请在项目的 .workbuddy/mcp.json 自行登记同名服务，避免和用户级条目重复。
4. 打开目标图纸，输入 TYMCP，核对文件名并同意本机访问。先结束 CAD 中的交互命令，在 WorkBuddy 里问“用 typc_status 查看当前图纸，再统计前十个图块”。想打开工具可说“用 typc_request_tool 启动 PLDY”。仍需在 CAD 确认并选择图框、纸张和输出位置。
5. 再次输入 TYMCP 或关闭授权图纸即可断开。授权面向当前 Windows 用户下的本机 MCP 客户端，不区分 WorkBuddy 和 Codex。移除服务时只删除 mcpServers 中的 typc 项。

详见[腾讯 MCP 指南](https://www.codebuddy.cn/docs/workbuddy/From-Beginner-to-Expert-Guide/Function-Description/MCP-Guide)。

## 在 CAD 内与 WorkBuddy 对话

此方向需要已注册的腾讯应用及授权服务。尚未配置时，TYAI → WorkBuddy 会显示「配置说明」。管理员完成下一节后再登录。

1. 在 WorkBuddy 中用自己的账户登录并开启本地助理，保持在线。若要让助理调用 TYPC，再完成上一节的 MCP 设置和图纸授权。
2. 在 CAD 输入 TYAI，左上角选 WorkBuddy，点「登录」。核对管理员提供的授权服务域名，点「打开授权页」，在腾讯页面核对登录账号并同意。将网页显示的 32 位一次性登录码粘贴回登录框，两分钟内有效，只能使用一次。请勿把登录码发给他人。
3. 登录成功后输入文字，回车发送。使用 WorkBuddy 本地助理的模型和账号额度。窗口按消息编号查询发送后的新消息，显示首批文本回复。审批、附件或长时间运行的任务请在 WorkBuddy 中查看。停止等待会断开窗口登录，已发出的任务仍可能执行。
4. 本地助理共用账号消息流。避免在其他设备同时提问。插件检测到其他用户消息时会提示到客户端核对。清空窗口不会删除腾讯侧历史或新建隔离会话。切换图纸不会清除本地助理上下文。涉及保密项目时，先核对单位数据政策。
5. 关闭窗口或退出登录会释放本地访问令牌。不会退出腾讯客户端或浏览器，也不会关闭 TYMCP。需要撤销应用权限时，在 WorkBuddy 应用管理中处理。

## 管理员部署授权服务

参考[腾讯开放平台 API](https://open.workbuddy.cn/docs/openapi)。使用单独的管理员包，普通用户只需要插件包。

1. 在腾讯 WorkBuddy 开放平台注册应用，申请 user.localassistant.readable 与 user.localassistant.invokable 两项权限。将 OAuth 回调设置为 https://你的授权服务域名/callback。使用专用 HTTPS 域名，回调必须与实际域名及端口完全匹配。
2. 在受控服务器安装 Node.js 22 或更高版本，将 auth.mjs 放在非公开目录。由服务管理器注入 WB_CLIENT_ID、WB_CLIENT_SECRET、WB_ORIGIN。WB_ORIGIN 格式如 https://auth.example.org，末尾不加斜杠。保管好应用密钥，不要写进脚本、仓库、插件包或客户端环境变量。
3. 运行 node --test auth.test.mjs 做模拟测试，再以受限服务账号运行 node auth.mjs。默认仅监听 127.0.0.1 的 8787 端口，可用 PORT 更改。通过受控的 HTTPS 反向代理转发 GET /login、GET /callback 和 POST /exchange，限制请求大小和访问频率。禁用请求正文、查询参数和凭据日志。建议仅向单位网络或 VPN 开放。该示例使用单实例内存，重启后未使用的登录码失效。
4. 服务通过浏览器 Cookie 和 state 关联授权回调，仅在服务端向腾讯换取令牌。客户端用一次性登录码领取短期访问令牌，随后直接访问腾讯的本地助理接口。服务不保存刷新令牌。令牌过期后重新登录。
5. 在每台 CAD 电脑上设置用户环境变量 TYPC_WORKBUDDY_AUTH 为同一 HTTPS 根地址。可在 PowerShell 执行下列命令，将示例域名改为实际域名，随后重启 CAD。

```powershell
[Environment]::SetEnvironmentVariable('TYPC_WORKBUDDY_AUTH','https://auth.example.org','User')
```

6. 联调时先发普通问题，确认账号、本地助理在线状态和回复，再用测试图纸验证 MCP 查询与启动确认。未配置应用、助理离线、授权过期、回调地址不一致或证书不受信任时，先检查对应设置，不要把应用密钥粘到 CAD。
