# 0.2.4 主窗口边缘

主界面 XAML 未绘制外圈边线；针对 Windows 11 合成窗口的边框，设置 DWMWA_BORDER_COLOR 为 DWMWA_COLOR_NONE，同时设置 DWMWCP_DONOTROUND，覆盖全屏矩形边缘。

初始化、显示、激活和外观变化时重新设置，避免系统状态切换后恢复默认框线。设置窗口保持普通系统窗口外观。

Release 构建及核心检查通过。诊断模式 `--benchmark-reopen` 验证设置调用成功及原有呼出回归；结果写入 `artifacts/performance-0.2.4.json`。DwmGetWindowAttribute 对此属性在当前系统返回 E_INVALIDARG，因此检查设置调用结果，不将回读失败解释为绘制失败。屏幕边缘视觉仍以实际显示为准。
