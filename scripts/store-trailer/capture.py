"""Record an isolated, independently repeatable take of each launcher interaction."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time

SHOTS = ("open", "search", "folder", "display", "appearance")
APPS = [
    ("calculator", "计算器", "Calculator", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
    ("notes", "记事本", "Notepad", "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"),
    ("paint", "画图", "Paint", "Microsoft.Paint_8wekyb3d8bbwe!App"),
    ("photos", "照片", "Photos", "Microsoft.Windows.Photos_8wekyb3d8bbwe!App"),
    ("clock", "时钟", "Clock", "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App"),
    ("camera", "相机", "Camera", "Microsoft.WindowsCamera_8wekyb3d8bbwe!App"),
    ("explorer", "文件资源管理器", "File Explorer", "explorer.exe"),
    ("terminal", "终端", "Terminal", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
    ("snip", "截图工具", "Snipping Tool", "Microsoft.ScreenSketch_8wekyb3d8bbwe!App"),
    ("sound", "录音机", "Sound Recorder", "Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe!App"),
    ("tasks", "任务管理器", "Task Manager", "System32/Taskmgr.exe"),
    ("characters", "字符映射表", "Character Map", "System32/charmap.exe"),
    ("remote", "远程桌面连接", "Remote Desktop", "System32/mstsc.exe"),
    ("magnify", "放大镜", "Magnifier", "System32/Magnify.exe"),
]


def await_file(directory, name, app, timeout):
    deadline = time.monotonic() + timeout
    while not (directory / name).exists():
        if (directory / "error.txt").exists():
            raise RuntimeError((directory / "error.txt").read_text(encoding="utf-8"))
        if app.poll() is not None or time.monotonic() > deadline:
            raise RuntimeError(f"Recording stopped while waiting for {name} in {directory}")
        time.sleep(.04)


def record(directory, args, ffmpeg, seconds, shot):
    movie = directory / "desktop.mp4"
    app = subprocess.Popen(args)
    camera = None
    try:
        await_file(directory, "ready", app, 35)
        with (directory / "recorder.log").open("wb") as log:
            draw_cursor = int(shot in ("folder", "display"))
            capture = ["-f", "lavfi", "-i", f"ddagrab=output_idx=0:framerate=30:draw_mouse={draw_cursor}"]
            # Keep the D3D11 surface on the GPU where AMF is available.
            for codec in (["-c:v", "h264_amf", "-bf", "0", "-b:v", "14M"],
                          ["-vf", "hwdownload,format=bgra,format=yuv420p", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "16"]):
                camera = subprocess.Popen([ffmpeg, "-hide_banner", "-loglevel", "warning", "-y", *capture,
                                           *codec, "-r", "30", "-fps_mode", "cfr", str(movie)],
                                          stdin=subprocess.PIPE, stderr=log)
                time.sleep(1.6)
                if camera.poll() is None:
                    break
            else:
                raise RuntimeError(f"Desktop Duplication failed. See {log.name}")
            (directory / "go").touch()
            await_file(directory, "take.json", app, seconds + 20)
            camera.communicate(b"q\n", timeout=15)
            if camera.returncode:
                raise RuntimeError(f"Desktop encoder failed. See {log.name}")
    finally:
        if camera is not None and camera.poll() is None:
            camera.kill()
            camera.wait()
        (directory / "stop").touch()
        try:
            app.wait(timeout=5)
        except subprocess.TimeoutExpired:
            app.kill()
            app.wait()
    colors = subprocess.check_output([ffmpeg, "-v", "error", "-i", str(movie), "-t", "5",
                                      "-vf", "crop=8:8:16:16,scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
    seen = False
    for i, (r, g, b) in enumerate(zip(colors[::3], colors[1::3], colors[2::3])):
        if r > 165 and g < 85 and b > 165:
            seen = True
        elif seen:
            (directory / "start-frame.txt").write_text(str(i))
            return
    raise RuntimeError(f"Missing desktop synchronization marker in {movie}")


def take(exe, locale, shot, work, ffmpeg):
    parent = work / locale
    parent.mkdir(parents=True, exist_ok=True)
    directory = Path(tempfile.mkdtemp(prefix=shot + "-", dir=parent))
    apps = []
    for key, zh, en, target in APPS:
        shell = "!" in target
        path = target if shell else str(Path(os.environ["WINDIR"]) / target)
        apps.append(dict(Id=key, Name=zh if locale == "zh-CN" else en, Kind="Shell" if shell else "File", Target=path))
    order = [app["Id"] for app in apps]
    folders, placements = [], {}
    if shot == "display":
        folder_id = "folder:art"
        folders.append(dict(Id=folder_id, Name="新建文件夹" if locale == "zh-CN" else "New folder", Children=["photos", "paint"]))
        order[2:4] = [folder_id]
        placements.update(paint=folder_id, photos=folder_id)
    profile = dict(Version=3, SourceLayoutInitialized=True, SmartSortDefault=False, UiLanguage=locale,
                   WindowedMode=True, Theme="Light", HideWallpaper=True, Guidance={"Enabled": False},
                   IconSize=72, NameFontSize=16, TranslucentTintOpacity=82, ManualApps=apps, Order=order, Folders=folders,
                   PlacementOverrides=placements)
    (directory / "settings.json").write_text(json.dumps(profile, ensure_ascii=False), encoding="utf-8")
    board = json.loads(Path(__file__).with_name("storyboard.json").read_text(encoding="utf-8"))
    seconds = next(scene["seconds"] for scene in board["scenes"] if scene["shot"] == shot)
    args = [str(exe), "--keep-open", "--background", f"--interaction-data={directory}",
            f"--shot-seconds={seconds}", f"--trailer-shot={shot}"]
    print(f"Recording {locale} / {shot}", flush=True)
    record(directory, args, ffmpeg, seconds, shot)
    # Update the pointer only after the new take passes all interaction checks.
    pointer = parent / (shot + ".json")
    pending = pointer.with_suffix(".tmp")
    pending.write_text(json.dumps(directory.name), encoding="utf-8")
    pending.replace(pointer)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("exe", type=Path)
    parser.add_argument("work", type=Path)
    parser.add_argument("locale", choices=["zh-CN", "en-US"])
    parser.add_argument("shot", choices=["all", *SHOTS])
    parser.add_argument("ffmpeg")
    args = parser.parse_args()
    for shot in SHOTS if args.shot == "all" else [args.shot]:
        if shot == "appearance":
            from appearance import capture
            capture(args.exe.resolve(), args.work.resolve(), args.locale)
            continue
        take(args.exe.resolve(), args.locale, shot, args.work.resolve(), args.ffmpeg)
