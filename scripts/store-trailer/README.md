# 微软商店介绍视频

在工程根目录运行以下命令，为简体中文和英文各制作一支 40 秒的 1080p 视频、一个从成片提取的 PNG 封面和一个 UTF-8 商品页标题。交付文件位于 `artifacts/store-trailer/<语言>/`。

```powershell
./scripts/New-StoreTrailer.ps1 -FfmpegDirectory C:/Tools/ffmpeg/bin
```

录制使用 Windows 11 的已解锁桌面、主显示器、Windows 动画和透明效果。开始前关闭计算器，录制期间将鼠标交给脚本。需要本工程的构建环境、隔离演示目录所列的系统应用、可用的 Alt+Space、Python 3.10+ 和 Pillow 9.1+。媒体工具包括带 `ddagrab`、`libx264`、AAC 的 FFmpeg 和 ffprobe。二者均在 PATH 时可省略目录参数。

## 采集与剪辑

- 媒体构建启动独立配置的真实应用，应用主题为浅色，图标为 72 DIP。每镜临时收起其他窗口和桌面图标，结束后恢复。桌面使用当前显示器的真实壁纸，片尾同样从实录提取壁纸画面。
- FFmpeg 通过 Windows Desktop Duplication 连续采集主屏，每秒 30 帧。有可用的 AMD AMF 编码器时直接编码 GPU 画面，也支持下载 GPU 画面后用 libx264 编码。录制前的小色块用于逐帧对齐操作时间，成片从色块消失后开始。
- 场景驱动实际的快捷键消息、搜索和启动入口、拖拽命中检测、文件夹开合与快捷设置菜单。鼠标在拖拽和菜单镜头中随实录采集。每个成功镜头的目录含完整录像 `desktop.mp4`、动作时间和窗口位置 `take.json`、剪辑起始帧。实录包含整个显示器的画面。
- 剪辑按真实控件和窗口位置取 16:9 满幅画面，将本地化说明作为 HUD 叠加在左上角。音效跟随本次录到的动作时间。脚本检查输出为 H.264/AAC、1920 × 1080、1200 帧，再完整解码并取封面。交付前检查呼出、展开和收起动画的中间帧，以及搜索框、文件夹和二级菜单的可读性。

## 重录和更新

```powershell
# 复用所有桌面录像，重新编排 HUD 文案和音效
./scripts/New-StoreTrailer.ps1 -Stage Render

# 重录并重剪英文文件夹镜头，其余镜头使用上次实录
./scripts/New-StoreTrailer.ps1 -Language en-US -Shot folder
```

`-Stage Capture` 仅录制，`-Stage Render` 仅合成。默认工作目录为 `%TEMP%/NcerLauncher-store-trailer`，可通过 `-WorkDirectory` 选择持久素材盘。`-OutputDirectory` 指定成片目录。`storyboard.json` 维护各段时长、两种语言的 HUD 文案及商店标题；增加镜头时长后需重录对应镜头。商店媒体规格见 [Microsoft Learn](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/screenshots-and-images)。

第 26–36 秒使用真实窗口截图依次叠放浅色、深色、透明、模糊和原图五种外观。单独更新该段使用 -Shot appearance。
