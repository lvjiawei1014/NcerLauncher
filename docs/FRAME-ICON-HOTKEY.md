# 0.2.5 验证

0.2.4 仅关闭 DWM 边框绘制，实际截图仍有完整白线。0.2.5 使用 FullScreen presenter；发布版截图确认屏幕左右和顶部不再有白框。

“必剪”、dev-sidecar 的旧缓存本身包含细矩形边缘。新版本优先从快捷方式 IconLocation 指定的图标文件与索引提取原始资源，失败回退 Shell。图标资源位置随应用目录记录保存，避免并行图片加载重复创建/释放 WScript COM 对象。icons-v4 与内存缓存同时以图标资源身份区分，资源改变后重新加载。发布版截图确认两个图标细框消失，Sticky Notes 等自定义图标保持正确。

常规设置组合键新增 Alt，与现有 Space 选择搭配。默认组合键不变；注册失败恢复原设置。53 项核心与 Shell 集成检查通过，包含 Alt+Space 保存恢复和资源变更缓存失效。

发布版 11 项运行检查全部通过，包含 FullScreen presenter、Alt+Space 原生注册、图片复用和搜索后恢复。结果：`artifacts/performance-0.2.5.json`。当前设备 Alt+Space 注册成功；其他软件已占用时仍会提示冲突。完整混合 DPI 多显示器矩阵未重复执行。
