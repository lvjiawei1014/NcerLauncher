"""Edit continuous desktop takes into a full-bleed trailer with localized HUD overlays."""
import argparse
from array import array
from functools import lru_cache
import json
import math
import os
from pathlib import Path
import subprocess
import tempfile
import wave

from PIL import Image, ImageDraw, ImageFilter, ImageFont, ImageOps

HERE = Path(__file__).resolve().parent
BOARD = json.loads((HERE / "storyboard.json").read_text(encoding="utf-8"))
FPS = BOARD["fps"]
SIZE = (1920, 1080)
SCENES = BOARD["scenes"]
DURATION = sum(scene["seconds"] for scene in SCENES)
INK = "#183244"
ICON = Image.open(HERE.parents[1] / "NcerLauncher/Assets/AppIcon.png").convert("RGBA")
ICON = ICON.crop(ICON.getbbox())


@lru_cache(None)
def font(px, zh=False, bold=False):
    face = ("msyhbd.ttc" if bold else "msyh.ttc") if zh else ("seguisb.ttf" if bold else "segoeui.ttf")
    return ImageFont.truetype(str(Path(os.environ["WINDIR"]) / "Fonts" / face), px)


def glass(width, height, radius):
    margin = 20
    layer = Image.new("RGBA", (width + 2*margin, height + 2*margin))
    shadow = Image.new("RGBA", layer.size)
    ImageDraw.Draw(shadow).rounded_rectangle((margin, margin+3, width+margin, height+margin+3),
                                            radius, fill=(14, 38, 51, 48))
    layer.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(8)))
    plate = ImageDraw.Draw(layer)
    plate.rounded_rectangle((margin, margin, width+margin, height+margin), radius,
                            fill=(250, 253, 251, 230), outline=(255, 255, 255, 243), width=2)
    return layer


def overlay(scene, locale):
    zh = locale == "zh-CN"
    caption = scene[locale]
    if scene["shot"] == "brand":
        im = glass(690, 224, 36)
        mark = ImageOps.contain(ICON, (132, 132), Image.Resampling.LANCZOS)
        im.alpha_composite(mark, (62, (im.height-mark.height)//2))
        d = ImageDraw.Draw(im)
        d.text((235, 109), "NcerLauncher", font=font(58, bold=True), fill=INK, anchor="lm")
        d.text((238, 172), caption, font=font(28, zh), fill="#46636c", anchor="lm")
        return im
    face = font(29, zh, True)
    text_width = math.ceil(face.getlength(caption))
    extra = 176 if scene.get("keys") else 0
    im = glass(111 + text_width + extra, 68, 23)
    mark = ImageOps.contain(ICON, (42, 42), Image.Resampling.LANCZOS)
    im.alpha_composite(mark, (37, 54-mark.height//2))
    d = ImageDraw.Draw(im)
    d.line((91, 39, 91, 69), fill="#bfcece", width=2)
    d.text((108, 54), caption, font=face, fill=INK, anchor="lm")
    if extra:
        x = 127 + text_width
        for key, w in zip(scene["keys"], (50, 75)):
            d.rounded_rectangle((x, 37, x+w, 71), 8, fill="#e5efed", outline="#b6cbc9")
            d.text((x+w/2, 54), key, font=font(20, bold=True), fill="#244e55", anchor="mm")
            x += w + 16
    return im


def take(work, locale, shot):
    parent = work / locale
    path = parent / json.loads((parent / (shot + ".json")).read_text())
    if not (path / "desktop.mp4").is_file():
        raise ValueError(f"Record the desktop take first: {locale}/{shot}")
    data = json.loads((path / "take.json").read_text(encoding="utf-8"))
    return path, data, int((path / "start-frame.txt").read_text())


def travel(points, column):
    # Smoothly move the editorial camera between real screen coordinates.
    expr = str(round(points[0][1][column], 4))
    for start, end in zip(points, points[1:]):
        delta = end[1][column] - start[1][column]
        if abs(delta) < .001:
            continue
        u = f"clip((on/{FPS}-{start[0]:.4f})/{end[0]-start[0]:.4f},0,1)"
        expr += f"+({delta:.4f})*({u})*({u})*(3-2*({u}))"
    return expr


def camera(data):
    rects, ev = data["rects"], data["events"]
    ox, oy, sw, sh = rects["screen"]
    # An undistorted 16:9 viewport; on a 16:10 screen it omits desktop/taskbar at the bottom.
    unit = min(sw//16, sh//9)
    unit -= unit % 2
    bw, bh = 16*unit, 9*unit
    left = (sw-bw)//2
    top = 0
    if "calculator" in rects:
        _, cy, _, ch = rects["calculator"]
        top = max(0, min(sh-bh, cy+ch+20-oy-bh))
    def view(x, y, width):
        width = min(width, bw)
        return (max(0, min(x-ox-left, bw-width)), max(0, min(y-oy-top, bh-width*9/16)), width)
    x, y, w, h = rects["window"]
    home = view(x+4, y+4, w-8)
    points = [(0, home)]
    if data["shot"] == "search":
        search = view(x+4, y+4, w*.79)
        points.extend([(.40, home), (1.10, search), (ev["enter"]-.2, search), (ev["enter"]+.3, home)])
        cx, cy, cw, ch = rects["calculator"]
        calc_width = max(cw*1.1, ch*.86*16/9)
        # Frame the actual display and keypad independently of the OS language.
        calc = view(cx+(cw-calc_width)/2, cy+ch*.15, calc_width)
        points.extend([(ev["calculator"], home), (ev["calculator"]+.72, calc)])
    elif data["shot"] == "folder":
        detail = view(x+w*.095, y+h*.095, w*.81)
        points.extend([(.3, home), (1.25, detail), (ev["expand"]-.45, detail),
                       (ev["expand"]-.02, home)])
    elif data["shot"] == "display":
        ax, ay, aw, ah = rects["option"]
        window = view(x, y+h-w*9/16+12, w)
        detail_width = max(w*.70, aw*2.8)
        detail = view(ax+aw-detail_width*.92, y+h-detail_width*9/16+64, detail_width)
        full = view(ox+left, oy, bw)
        points = [(0,window), (.25,window), (1.05,detail), (ev["fullscreen"]-.14,detail),
                  (ev["fullscreen"]+.57,full)]
    px, py, pw = (travel(points, k) for k in range(3))
    return (f"crop={bw}:{bh}:{left}:{top},"
            f"zoompan=z='iw/({pw})':x='{px}':y='{py}':d=1:fps={FPS}:s=1920x1080,setsar=1")


def soundtrack(path, cues):
    rate = 48000
    audio = array("h", [0]) * (rate * DURATION)
    tones = {"tap": (.065, [950, 1450]), "open": (.36, [440, 660]), "drop": (.23, [315, 630]),
             "end": (.82, [440, 554.37, 659.25])}
    for when, cue in cues:
        duration, notes = tones[cue]
        for i in range(round(duration*rate)):
            t = i/rate
            env = min(1,t/.008)*math.exp(-5*t/duration)*min(1,(duration-t)/.012)
            value = sum(math.sin(2*math.pi*f*t) for f in notes)
            audio[round(when*rate)+i] += round(5400*env*value/len(notes))
    with wave.open(str(path), "wb") as wav:
        wav.setparams((1, 2, rate, 0, "NONE", ""))
        wav.writeframes(audio.tobytes())


def render(work, out, locale, ffmpeg, ffprobe):
    target = out/locale
    target.mkdir(parents=True, exist_ok=True)
    command = [ffmpeg, "-filter_complex_threads", "2", "-threads", "2", "-hide_banner", "-loglevel", "error", "-y"]
    cues, elapsed = [], 0
    with tempfile.TemporaryDirectory(dir=work, prefix="edit-") as scratch, tempfile.TemporaryDirectory(dir=target) as export:
        temp, export = Path(scratch), Path(export)
        clips = []
        for scene in SCENES:
            shot = scene["shot"]
            print(f"Editing desktop recording: {locale} / {shot}", flush=True)
            if shot == "appearance":
                from appearance import clip as render_appearance
                asset = temp/"appearance.mp4"
                render_appearance(work, locale, ffmpeg, asset, scene["seconds"])
                clips.append(asset)
                elapsed += scene["seconds"]
                continue
            brand = shot == "brand"
            path, data, start = take(work, locale, "open" if brand else shot)
            seconds = scene["seconds"]
            if not brand and seconds > data["seconds"]:
                raise ValueError(f"Retake {shot} for the longer edit.")
            hud = temp/(shot + ".png")
            overlay(scene, locale).save(hud)
            frames = seconds * FPS
            if brand:
                # Hold a clean frame of the user's actual wallpaper before the launcher opens.
                start += 3
                source = f"trim=start_frame={start}:end_frame={start+1},setpts=PTS-STARTPTS," + camera(data) + f",tpad=stop_mode=clone:stop_duration={seconds}"
                position = "(W-w)/2:(H-h)/2"
                cues.append((elapsed+.26,"end"))
            else:
                source = f"trim=start_frame={start}:end_frame={start+frames},setpts=PTS-STARTPTS," + camera(data)
                position = "18:16"
                for event, t in data["events"].items():
                    if event == "calculator":
                        continue
                    tone = "drop" if event == "drop" else "open" if event in ("expand","open","fullscreen") else "tap"
                    cues.append((elapsed+t,tone))
            filters = (f"[0:v]{source}[view];[1:v]format=rgba,fade=t=in:d=0.18:alpha=1[hud];"
                       f"[view][hud]overlay={position}:shortest=1,format=yuv420p,settb=1/{FPS},setpts=N[v]")
            clip = temp/(shot+".mp4")
            subprocess.run([*command, "-i", str(path/"desktop.mp4"), "-loop", "1", "-framerate", str(FPS), "-i", str(hud),
                            "-filter_complex", filters, "-map", "[v]", "-an", "-frames:v", str(frames),
                            "-r", str(FPS), "-fps_mode", "cfr", "-video_track_timescale", "90000",
                            "-c:v", "libx264", "-threads", "2", "-x264-params", "rc-lookahead=12", "-preset", "veryfast", "-crf", "21", "-maxrate", "4M", "-bufsize", "6M",
                            "-color_primaries", "bt709",
                            "-color_trc", "bt709", "-colorspace", "bt709", str(clip)], check=True)
            clips.append(clip)
            elapsed += seconds
        (temp/"clips.txt").write_text("".join(f"file '{p.name}'\n" for p in clips))
        soundtrack(temp/"audio.wav", cues)
        movie = export/"NcerLauncher.mp4"
        subprocess.run([*command, "-f", "concat", "-safe", "1", "-i", str(temp/"clips.txt"), "-i", str(temp/"audio.wav"),
                        "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "aac", "-b:a", "128k",
                        "-movflags", "+faststart", "-metadata", "title="+BOARD["titles"][locale], str(movie)], check=True)
        info = json.loads(subprocess.check_output([ffprobe,"-v","error","-show_streams","-show_format","-of","json",str(movie)]))
        v = next(s for s in info["streams"] if s["codec_type"] == "video")
        a = next(s for s in info["streams"] if s["codec_type"] == "audio")
        if not (v["codec_name"] == "h264" and (v["width"],v["height"]) == SIZE and v["avg_frame_rate"] == f"{FPS}/1"
                and int(v["nb_frames"]) == DURATION*FPS and abs(float(info["format"]["duration"])-DURATION)<.06
                and movie.stat().st_size < 2_000_000_000 and a["codec_name"]=="aac"):
            raise RuntimeError(f"Unexpected trailer: {v['nb_frames']} frames, {v['avg_frame_rate']} fps, "
                               f"{info['format']['duration']} seconds, {v['width']}x{v['height']}, {a['codec_name']}")
        subprocess.run([*command, "-xerror", "-i", str(movie), "-f", "null", "-"], check=True)
        subprocess.run([*command, "-ss", str(BOARD["posterSecond"]), "-i", str(movie), "-frames:v","1", str(export/"thumbnail.png")], check=True)
        (export/"title.txt").write_text(BOARD["titles"][locale]+"\n",encoding="utf-8")
        for p in export.iterdir():
            p.replace(target/p.name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("work", "out", "locale", "ffmpeg", "ffprobe"):
        parser.add_argument(arg)
    args = parser.parse_args()
    render(Path(args.work), Path(args.out), args.locale, args.ffmpeg, args.ffprobe)


