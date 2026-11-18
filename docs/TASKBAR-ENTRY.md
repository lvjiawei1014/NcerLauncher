# 主屏任务栏入口（实验性）

设置 → 常规 → **主屏任务栏入口（实验性）**。默认关闭；启用后在主屏原生底部任务栏新增 48 DIP 的启动器按钮，保留开始按钮、小组件和托盘。左键在主屏打开启动器并聚焦搜索框，右键可打开设置或关闭入口。登录自启动仍是独立设置。

## 支持边界

- 当前适配 `Taskbar.View.dll` 文件版本 **2609.12001.100.0**，验证基线为 Windows 11 25H2 x64、Build 26200.9974。
- 其他任务栏模块版本、非底部任务栏无法启用；第三方修改/替换任务栏不在支持范围。操作系统更新后应重新验证模块版本，不能仅放宽版本判断。
- 这是通过 XAML diagnostics 加载的 Explorer 内部扩展，不是微软支持的任务栏插件接口。依赖任务栏内部视觉树结构，暂不将未验证的 Windows 配置视作已支持。
- 主窗口继续保持原有任务栏/切换器隐藏行为；托盘和快捷键不依赖本扩展。

## 组件与生命周期

- `NcerTaskbarEntry.dll`：C++/WinRT，使用 Explorer 自己的 Windows XAML 栈。只在任务栏 UI 线程操作控件；新增按钮是 `TaskbarFrame.RootGrid` 的子项，图标列表左右各预留 48 DIP，以保持居中布局中心不变。关闭时恢复原本的本地 Margin 值或解除本地覆盖。
- `NcerTaskbarHost.exe`：在当前用户会话定位 Explorer，检查模块版本和任务栏方向，通过 `InitializeXamlDiagnosticsEx` 加载 DLL。管理进程与 DLL 之间的命名事件仅授权当前用户；Explorer 中的点击回调只发送事件，不阻塞 Shell。
- `TaskbarEntryService`：启动/停止管理进程，显示状态，按 SHA-256 缓存 DLL。Explorer 退出前，已停用 DLL 保持惰性加载，避免回调仍在运行时卸载；因此安装目录不会被 DLL 占用。缓存位于 `%LOCALAPPDATA%/NcerLauncher/taskbar-modules`，旧缓存可在注销后清理。
- 管理进程监控启动器退出；DLL 也监控管理进程退出并在下次 UI 定时检查时移除按钮。正常停用等待恢复通知，最多 3 秒；UI 卡死时只能记录未确认恢复，不能承诺强制恢复，也不自动重启 Explorer。
- Explorer 更换 PID 后重新检查版本并连接；60 秒内累计第三次重连停止，以免不断向异常 Shell 加载扩展。设置中关闭再打开可显式重试。

## 激活协议

`--open --monitor=primary` 明确定位主屏，`--settings` 打开设置。普通启动仍按原有鼠标所在显示器定位。

单实例激活改用按用户及隔离配置区分的命名管道。服务端启用 `PipeOptions.CurrentUserOnly`；每个连接只接受一个字节：`O` 普通打开、`P` 主屏打开、`S` 设置、`D` 关闭任务栏入口。未知请求丢弃，未发送数据的连接在 1 秒后断开。正常第二实例最多等待 3 秒；只有普通打开保留旧广播唤醒回退。

按钮触发时逐级转交前台激活权限。已打开的启动器收到 `P` 时只移动到主屏并激活，不清空当前搜索。启动器未响应管道时，管理进程启动指定绝对路径的启动器，由单实例机制完成归并。

## 构建和验证

需安装 Visual Studio C++ x64 工具链及 Windows SDK C++/WinRT 头文件。正常 `dotnet build` / `dotnet publish` 会构建并复制 `TaskbarEntry/` 下的两个原生文件；没有额外运行时安装依赖。

```powershell
dotnet run --project tests/NcerLauncher.Tests.csproj -c Release
./scripts/Test-TaskbarEntry.ps1
```

后一个命令会**短暂修改当前主屏任务栏**，使用隔离启动器配置，结束时停用扩展并退出测试启动器。结果、任务栏 XAML 渲染图和恢复报告位于 `artifacts/taskbar-validation/<时间>/`。验证内容包括真实按钮的 Automation Invoke、主屏定位、搜索焦点、可见项目让位、关闭恢复、无须重启 Explorer 的重新启用、快速切换，以及管理进程意外退出后的恢复。屏幕外虚拟化缓存项不参与可见几何检查。

`Build-TaskbarProbe.ps1` 是独立的诊断工具：默认构建只读视觉树探测器；显式 `-LayoutProbe` 构建会暂时插入测试按钮并自动恢复。它不随应用发布。重复构建已加载的探测 DLL 时应使用新的输出目录，不应为此结束 Explorer。

尚需发布前手动覆盖：居中/靠左、小组件开关、自动隐藏、100%/150%/200% 缩放、多显示器主屏切换、高对比度、休眠恢复，以及真实 Explorer 重启。当前桌面上的自动化通过不能替代这些矩阵测试。

诊断日志：`%LOCALAPPDATA%/NcerLauncher/taskbar-diagnostics.log`。若设置显示不兼容，保留托盘/快捷键入口，等待该模块版本完成验证。

## 技术依据

- [微软 InitializeXamlDiagnosticsEx](https://learn.microsoft.com/en-us/windows/win32/api/xamlom/nf-xamlom-initializexamldiagnosticsex)
- [微软 XAML diagnostics 接口](https://learn.microsoft.com/en-us/windows/win32/api/xamlom/)

代码独立实现，没有复制或捆绑 Windhawk / TranslucentTB 的代码及运行时。
