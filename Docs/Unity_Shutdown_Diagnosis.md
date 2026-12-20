# Unity 退出卡住诊断

本机采样时间：2026-11-19 13:05–13:12，系统时区 UTC+8。

Unity 版本 2022.3.55f1c1，项目 D:/unityProject/star-main。Unity.exe PID 13524，主窗口句柄为 0，Editor.log 最后写入时间为 12:58:11。日志记录了布局保存、资源导入收尾及许可证连接断开。两条线程持续消耗 CPU，进程没有完成退出。

两次独立原生调用栈采样：

```text
主线程 8352:
Application::Terminate
Application::CoreShutdown
JobSystem::ShutdownJobThreads
ujob_shutdown
ujob_wait_all
guest_work_until
lane_try_steal

工作线程 26672:
worker_thread_routine
ujob_execute_job
CurlExecutor::CurlExecute
curl_multi_perform（首次采样）/ RtlEnterCriticalSection（第二次采样）
```

结论：退出时 Unity 原生 Job System 等待未结束的 Curl 网络任务，导致窗口消失后后台进程仍无法退出。已定位阻塞所在模块，尚未定位具体 URL、请求发起方或触发条件，不能直接归因于搬运脚本或 MCP。进程另有一个远程 HTTPS CLOSE_WAIT 连接；仅此不能证明它就是阻塞任务对应连接。

Computer Use 原生管道不可用，未通过桌面工具操作窗口。采样脚本位于 Temp/UnityShutdownDiagnosis/Get-UnityNativeStack.ps1，线程暂停后在 finally 中恢复；未结束或修改目标进程。

保留证据于 Logs/UnityShutdown-20261119/：两份原生调用栈、磁盘上的主场景副本、Temp/__Backupscenes/0.backup 副本。后者是已有备份，不能保证覆盖退出前全部未保存改动。

用户回复“结束吧”后，再次核实 PID 13524 的可执行文件为 Unity.exe，启动参数项目路径为 D:/unityProject/star-main，随后仅强制结束该进程，已确认退出。未主动结束其他进程、重启编辑器或修改项目运行逻辑。

恢复建议：经用户确认后，仅结束核实过的该项目 Unity.exe 残留进程，再重新打开项目。若复发，需在新会话记录活跃 UnityWebRequest 及超时/退出取消行为，或在项目副本中比较更新后的 Unity 2022.3 补丁版本。当前不据此修改插件、系统网络或编辑器版本。
