# 0.2.6 展开过渡与任务栏验证

主窗口使用原生 LWA_ALPHA 整体渐入/渐出，开启约 300ms、关闭约 180ms，缓出曲线。Surface 在相同进度下由 94% 缩放至原大小；清晰/模糊壁纸交叉过渡。壁纸后台解码并复用，图片未就绪不阻塞显示；透明或动画关闭、高对比度时降级为立即显示的实色界面。

WindowTransition 在 UI 线程以单调时钟采样。反向切换先取当前曲线进度，再按剩余距离缩短时长；旧的异步关闭回调通过显示代次失效。退出时停止计时器。原生透明度调用失败会移除分层样式、恢复不透明显示。

启动不再提前显示窗口；以零透明度完成 XAML 加载后，普通启动进入展开流程，后台启动隐藏驻留并预热壁纸。主窗口保留 FullScreen presenter、IsShownInSwitchers=false；WM_STYLECHANGING 中维持 TOOLWINDOW 并清除 APPWINDOW，防止框架在激活、全屏或透明度变化时覆盖设置。设置窗口不使用此处理。

## 最终发布版验证

- Release 构建、自包含发布和 0.2.6 安装包生成成功。
- 19 项运行检查全部通过：全屏、原生透明度、任务栏与切换器隐藏、双壁纸缓存、快速连续切换、反向过渡、立即显示/隐藏，以及原有缓存、搜索和布局检查。
- 10 次常驻呼出处理耗时中位数 31.86ms；包括展开动画的完成时间中位数 353.86ms。累计网格重建和图标解码均为 0。机器负载与计时器调度会影响实际动画完成时间。
- `artifacts/performance-0.2.6.json` 保存 313 条逐帧参数记录及检查结果；这是动画参数记录，不是屏幕录像或物理显示首帧测量。
- `artifacts/background-0.2.6.json` 确认 RootLoaded=true、Hidden=true、State=Hidden、IsShownInSwitchers=false，后台初始化不会停留在透明可见窗口状态。
- 开发期间截图已确认窗口整体可显示、边框未恢复。最终 TOOLWINDOW 样式使当前截图工具的窗口清单不再列出主窗口，未生成最终桌面录像。

无动画模式通过过渡控制器验证；系统高对比度/透明度切换及混合 DPI 多屏矩阵尚需实际设备验收。本次未重复执行安装升级。

依据：[Windows 分层窗口透明度](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setlayeredwindowattributes)、[AppWindow.IsShownInSwitchers](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.windowing.appwindow.isshowninswitchers)。
