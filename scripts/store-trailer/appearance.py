"""Capture localized appearance presets and animate their real windows over desktop footage."""
import ctypes
from ctypes import wintypes
import json
import math
from pathlib import Path
import subprocess
import tempfile
import time
from PIL import Image, ImageDraw, ImageGrab, ImageStat

PRESETS = [
    ("Light", True, True, "浅色模式", "Light mode"),
    ("Dark", True, True, "深色模式", "Dark mode"),
    ("Light", True, True, "透明背景", "Transparent background"),
    ("Light", False, True, "模糊背景", "Blurred wallpaper"),
    ("Light", False, False, "原图背景", "Original wallpaper"),
]


def capture(exe, work, locale):
    user = ctypes.windll.user32
    user.SetThreadDpiAwarenessContext(-4)
    root = work / locale
    original = root / json.loads((root/"open.json").read_text())
    state = json.loads((original/"settings.json").read_text(encoding="utf-8-sig"))
    destination = root/"appearance"
    destination.mkdir(exist_ok=True)
    shell = '(New-Object -ComObject Shell.Application).'
    def desktop(action):
        subprocess.run(["powershell","-NoProfile","-Command",shell+action+"()"],check=True,creationflags=subprocess.CREATE_NO_WINDOW)
    desktop("MinimizeAll")
    try:
        for i,(theme, hide, blur, _, _) in enumerate(PRESETS):
            directory = Path(tempfile.mkdtemp(dir=destination))
            state.update(Theme=theme,HideWallpaper=hide,BlurWallpaper=blur,WindowedMode=True,
                         TranslucentTintOpacity=40 if i==2 else 82)
            (directory/"settings.json").write_text(json.dumps(state),encoding="utf-8")
            app = subprocess.Popen([str(exe),"--keep-open","--interaction-data="+str(directory)])
            try:
                end=time.monotonic()+15
                while time.monotonic()<end:
                    hwnd=user.FindWindowW(None,"NcerLauncher")
                    pid=wintypes.DWORD()
                    user.GetWindowThreadProcessId(hwnd,ctypes.byref(pid))
                    if pid.value==app.pid and user.IsWindowVisible(hwnd): break
                    time.sleep(.12)
                else: raise RuntimeError("Appearance window did not open")
                time.sleep(2.2)
                rect=wintypes.RECT()
                if ctypes.windll.dwmapi.DwmGetWindowAttribute(hwnd,9,ctypes.byref(rect),ctypes.sizeof(rect)) != 0:
                    raise RuntimeError("Cannot locate physical window bounds")
                im=ImageGrab.grab(bbox=(rect.left+3,rect.top+3,rect.right-3,rect.bottom-3))
                if max(ImageStat.Stat(im.resize((100,80))).stddev)<5: raise RuntimeError("Blank appearance capture")
                im.thumbnail((1450,1020),Image.Resampling.LANCZOS)
                im.save(destination/f"{i}.png")
            finally:
                app.terminate()
                app.wait()
    finally:
        desktop("UndoMinimizeALL")


def clip(work, locale, ffmpeg, target, seconds):
    from render import take, overlay
    root,data,start=take(work,locale,"open")
    import io
    raw=subprocess.check_output([ffmpeg,"-v","error","-ss",str((start+3)/30),"-i",str(root/"desktop.mp4"),
        "-frames:v","1","-vf","scale=1920:-2,crop=1920:1080:0:0","-f","image2pipe","-c:v","png","-"])
    base=Image.open(io.BytesIO(raw)).convert("RGB")
    cards=[]
    for i,preset in enumerate(PRESETS):
        im=Image.open(work/locale/"appearance"/f"{i}.png").convert("RGB")
        im.thumbnail((1260,890),Image.Resampling.LANCZOS)
        mask=Image.new("L",im.size)
        ImageDraw.Draw(mask).rounded_rectangle((0,0,im.width-1,im.height-1),18,fill=255)
        hud=overlay({"shot":"appearance",locale:preset[3 if locale=="zh-CN" else 4]},locale)
        cards.append((im,mask,hud))
    encoder=subprocess.Popen([ffmpeg,"-v","error","-y","-f","rawvideo","-pix_fmt","rgb24","-s","1920x1080","-r","30","-i","-",
        "-c:v","libx264","-threads","2","-tune","zerolatency","-crf","21","-maxrate","4M","-bufsize","6M","-preset","veryfast","-pix_fmt","yuv420p","-video_track_timescale","90000",str(target)],stdin=subprocess.PIPE)
    try:
        for frame in range(seconds*30):
            t=frame*len(cards)/(seconds*30)
            i=int(t); u=min(1,(t-i)*4); s=1-(1-u)**3
            im,mask,hud=cards[i]
            x,y=165+i*86,112+i*13
            canvas=base.copy()
            canvas.paste(im,(x+round(140*(1-s)),y+round(36*(1-s))),mask.point(lambda a:round(a*s)))
            canvas.paste(hud,(18,10),hud)
            encoder.stdin.write(canvas.tobytes())
            if frame+1==(i+1)*seconds*30//len(cards): base.paste(im,(x,y),mask)
    finally:
        encoder.stdin.close()
        if encoder.wait(): raise RuntimeError("Appearance encoding failed")



