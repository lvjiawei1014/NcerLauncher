# 0.2.7 验证记录

## 修改

- 首次显示之前设置 `NonRudeHWND=1`，在显示、激活和显示器变化时检查。保留全屏外观与任务栏隐藏；不读写 Windows 免打扰配置。失败时向本地 `window-diagnostics.log` 记录错误。
- 搜索框各状态使用半透明底色及均匀细描边，原生输入和清空功能保留，文字与占位符垂直居中。
- 文件夹/翻页动画不再修改布局 Offset；翻页改为 Translation，文件夹布局完成后才开始缩放，并提供真实动画完成信号与取消代次。
- 文件夹背景正常使用 80% 不透明度主题底色；透明关闭或高对比度使用实色。标题默认居中显示，点击/Enter/F2 编辑，Enter/失焦保存、Esc 取消；空白恢复原名，组词期间不提交。标题模板未包含清空按钮。

## 最终验证

- Release 自包含发布和 0.2.7 安装包生成成功；53 项核心/Shell 集成检查通过。
- 最终发布文件的 30 项运行检查全部通过，结果为 `artifacts/performance-0.2.7-final.json`，覆盖居中、草稿刷新保留、取消编辑、空白名称、无清空按钮、半透明背景、取消旧打开回调及原有呼出缓存检查。
- 一次并行负载下，原固定 250ms 等待早于文件夹动画结束，居中断言提前取值；已改为等待真实合成动画完成信号，最终检查通过。
- 最终通知查询返回前/中/后均为 `5`（QUNS_ACCEPTS_NOTIFICATIONS）；同一记录中 `LauncherForegroundDuringQuery=false`。这反映查询时系统允许通知，但不能单独证明“前台启动器 + 全屏自动免打扰开启”的完整情形。开发首轮也观察到显示期间为 5；另一次为 2，说明系统全局查询受实际前台应用影响。
- 已验证窗口标记存在，不将标记成功单独等同于所有 Windows 通知规则验收。尚需人工在确认自动规则开启的设备上，对比前台启动器及通知中心实际状态，并检查用户主动开启免打扰的保持行为。

## 画面

诊断模式使用 WinUI RenderTargetBitmap 保存实际控件渲染，不包含系统桌面及原生窗口边框：

- `artifacts/search-focused-0.2.7.png`：聚焦搜索框无底部亮线，文字居中。
- `artifacts/folder-display-0.2.7.png`：面板居中、半透明背景、标题居中。
- `artifacts/folder-edit-0.2.7.png`：居中编辑，未出现清空按钮。

已检查上述图片。不同输入法的真实组词、浅色/高对比度/透明关闭的完整人工流程及混合 DPI 多屏矩阵未在本轮全部执行。配置格式未改变，本次未重复安装升级测试。

参考：[Microsoft 对 NonRudeHWND 的说明](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-itaskbarlist2-markfullscreenwindow)、[通知状态枚举](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ne-shellapi-query_user_notification_state)。
