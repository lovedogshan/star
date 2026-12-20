# Unity MCP 连接诊断

本次诊断确认 Unity 与 HTTP MCP 服务已连接，Codex 当前对话没有绑定到就绪的 Unity MCP 客户端。

- 客户端配置 `C:/Users/Administrator/.codex/config.toml` 的 `mcp_servers.unityMCP.url` 为 `http://127.0.0.1:8080/mcp`。
- `GET /health` 返回 200、healthy。
- MCP initialize 握手成功，tools/list 返回 Unity 工具。
- `mcpforunity://instances` 返回 `star-main@e39389dc0fd0d27c`。
- `mcpforunity://editor/state` 与 execute_code 均可调用，项目路径为 `D:/unityProject/star-main/Assets`。
- Codex 本地日志记录 `omitting MCP server without an exact ready client server_name=unityMCP`。这说明当前工具绑定未就绪；不能据此断定具体启动失败原因。

当前可通过 Temp/Invoke-UnityMcp.ps1 访问同一本地 MCP 服务，已完成代码刷新、回归检查、进入/停止 Play 和场景通道验证。无需继续重启 Unity。若需恢复 Codex 原生工具列表，保持 Unity MCP 服务运行后重新启动 Codex，查看 MCP 设置中 unityMCP 的加载状态。此步骤尚未验证能够恢复绑定。

此次未改动用户 MCP 配置，也未关闭 Codex。官方文档 HTTPS 获取受到 403 限制，以上结论来自本机配置、日志与实际握手结果。
