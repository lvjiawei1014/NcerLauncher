# NcerLauncher

Windows 11 x64 上的经典全屏应用启动台。C# / .NET 10 / WinUI 3，非打包桌面应用。

## 0.2.0：来源目录与圆角图标

- 保留用户和公共开始菜单“程序”目录的完整层级；相同相对路径合并，没有来源目录的应用保留在主界面。
- 首次升级按来源归组，已有自建文件夹、隐藏和别名保留。之后手动移动与排序优先，新应用归入来源目录。
- 文件夹支持子目录、返回按钮、路径导航；右键“移动到文件夹”打开目录选择器，支持移到主界面。禁止形成循环目录。
- 搜索结果显示当前完整目录路径，较长路径可悬停查看。
- 所有应用使用统一圆角底板，原图标等比居中且不裁切，文件夹使用九宫格预览。
- 配置升级为版本 2；升级前的独立备份为 `%LOCALAPPDATA%/NcerLauncher/settings.json.v1-backup`，正常保存不会覆盖它。
- 恢复旧版布局时先退出托盘程序，备份当前配置，再将上述 v1 备份复制为 `settings.json`。重新运行 0.2.0 会再次执行迁移；如需回退到旧版行为，应使用 0.1.0 程序。

## 使用

- 按 `Ctrl+Alt+Space` 呼出或收起，也可单击托盘图标。
- 直接输入名称、拼音或首字母搜索；方向键选择，Enter 打开。
- 滚轮、触摸板横向滚动、分页圆点和 PageUp / PageDown 翻页。
- 拖动排序；在另一应用中央停留 600ms 后松手创建文件夹；停留屏幕边缘翻页。
- 右键重命名、创建/移入文件夹、移回主界面、隐藏或调整顺序。
- 设置支持主题、图标大小、快捷键、开机启动、添加 exe/lnk、恢复隐藏应用。
- Esc 依次取消拖拽、清空搜索、返回上一级、关闭顶层文件夹、收起。关闭窗口保留托盘；彻底退出使用托盘菜单。
- 开机启动默认关闭，启用后静默常驻托盘。

应用从 Windows AppsFolder 和开始菜单读取，不扫描硬盘。排除明显卸载入口；便携应用可手动添加。商店应用使用系统 Shell 身份启动。

## 构建与验证

需要 Windows 11、.NET 10 SDK、Windows SDK 26100 和 WinUI 开发工具。

```powershell
dotnet build NcerLauncher/NcerLauncher.csproj -p:Platform=x64
dotnet run --project tests/NcerLauncher.Tests.csproj
./scripts/Build.ps1 -Installer
```

安装包构建额外需要 Inno Setup 6。发布版包含 .NET 与 Windows App SDK 运行时，位于 `artifacts/publish`；按用户安装包位于 `artifacts/installer`，不需要管理员权限。

开发时直接运行构建目录内的 `NcerLauncher.exe`。`--background` 表示仅常驻托盘；`--keep-open` 是界面测试参数，暂时禁用失焦收起。正常使用无需参数。

## 结构

- `Core`：应用身份、配置、布局及拼音搜索；不依赖 WinUI。
- `Services`：Shell 枚举/启动、托盘/快捷键、壁纸和保留透明度的图标缓存。
- `ViewModels`：应用索引与用户状态协调。
- `MainWindow`：启动台布局、输入、文件夹和拖拽交互。
- `SettingsWindow`：原生设置窗口。
- `tests`：独立可运行的核心回归测试与 500 应用搜索基准。

## 数据

所有数据保存在 `%LOCALAPPDATA%/NcerLauncher`：设置和布局 `settings.json`、上一有效备份 `.bak`、索引 `catalog.json`、图标与背景缓存。配置损坏时保留 `.damaged` 并尝试恢复备份。隐藏和重命名仅影响启动器，不修改应用本身。升级和卸载保留用户布局数据。

## 验证边界

核心回归覆盖排序保持、文件夹移入/移出、空文件夹清理、拼音匹配、隐藏/别名、配置恢复及 500 应用搜索。UI 验证记录见 `docs/VALIDATION.md`。混合 DPI、多显示器拔插和完整硬件性能矩阵需要对应设备实测，不能由本机单屏结果替代。

技术依据：[Windows AppsFolder](https://learn.microsoft.com/en-us/windows/win32/shell/knownfolderid)、[全局快捷键](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey)、[官方 WinUI 项目模板](https://github.com/microsoft/WindowsAppSDK/tree/main/dev/Templates/Dotnet)。
