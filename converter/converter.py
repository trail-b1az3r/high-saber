"""converter.highsaber.ing: turn a video or an audio file into .ancl, .anne or .vmf1.

A small web service for HighSaber's PC. It takes one upload at a time per visitor, converts it on the
processor (never the graphics card) at the lowest priority, one job at a time, and deletes every
file a few hours later. The codecs come from a checkout of trail-b1az3r/vmf1 (VMF1_DIR).

Run:  python3 converter.py           (listens on 127.0.0.1:7495; see README.md for every setting)
"""
from __future__ import annotations

import asyncio
import json
import os
import re
import secrets
import shutil
import signal
import sys
import time
from collections import deque
from contextlib import asynccontextmanager
from dataclasses import asdict, dataclass, field
from pathlib import Path

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import FileResponse, JSONResponse, Response

HERE = Path(__file__).resolve().parent


def _env(name, default, kind=str):
    v = os.environ.get(name)
    return kind(v) if v not in (None, "") else default


# ---- settings (environment) -------------------------------------------------------------------------------------
DATA = Path(_env("CONVERTER_DATA", str(Path.home() / ".local/share/highsaber-converter"))).expanduser()
VMF1_DIR = Path(_env("VMF1_DIR", str(Path.home() / ".local/lib/highsaber-converter/vmf1"))).expanduser()
ANCLE_BIN = _env("ANCLE_BIN", str(VMF1_DIR / "ancle/build/ancle"))
ANLE_BIN = _env("ANLE_BIN", "")  # found by anle_command() when empty
VMF1_PYTHON = _env("VMF1_PYTHON", sys.executable)
FFMPEG = _env("FFMPEG", shutil.which("ffmpeg") or "ffmpeg")
FFPROBE = _env("FFPROBE", shutil.which("ffprobe") or "ffprobe")

MAX_UPLOAD_MB = _env("CONVERTER_MAX_MB", 95, int)          # Cloudflare's free plan takes 100 MB per request
KEEP_HOURS = _env("CONVERTER_KEEP_HOURS", 6.0, float)       # like the replayer's /artifact videos
MAX_GB = _env("CONVERTER_MAX_GB", 8.0, float)               # room all jobs together may take
MIN_FREE_GB = _env("CONVERTER_MIN_FREE_GB", 20.0, float)    # stop taking uploads when the disk is this full
QUEUE_MAX = _env("CONVERTER_QUEUE", 6, int)                 # jobs waiting at once, everyone together
PER_ADDRESS_HOUR = _env("CONVERTER_PER_HOUR", 6, int)       # jobs an internet address may start in an hour
AUDIO_MAX_MIN = _env("CONVERTER_AUDIO_MINUTES", 30.0, float)
VIDEO_MAX_MIN = _env("CONVERTER_VIDEO_MINUTES", 5.0, float)
JOB_TIMEOUT_MIN = _env("CONVERTER_TIMEOUT_MINUTES", 45.0, float)
CPUS = _env("CONVERTER_CPUS", "")                           # taskset list such as "6,7"; empty: any
THREADS = _env("CONVERTER_THREADS", 2, int)

MAX_BYTES = MAX_UPLOAD_MB * 1024 * 1024
JOBS = DATA / "jobs"

# What ffprobe may call an upload. Anything else (playlists, image sequences, concat lists, raw data) is
# refused, so a file can't make ffmpeg read other files of the PC or reach the network.
ALLOWED_FORMATS = {
    "mov", "mp4", "m4a", "3gp", "3g2", "mj2", "matroska", "webm", "avi", "flv", "mpegts", "ogg", "wav", "w64",
    "flac", "mp3", "aac", "aiff", "caf", "asf", "wv", "ape", "tta", "amr", "ac3", "eac3", "dts", "truehd", "mpeg",
    "mpegvideo", "ivf", "obu", "h264", "hevc", "m4v", "au", "voc", "opus",
}
ANCL_BITRATES = (48, 64, 96, 128, 160, 192, 256, 320)
VIDEO_HEIGHTS = (480, 720, 1080)
OUT_EXT = {"ancl": ".ancl", "anne": ".anne", "vmf1": ".vmf1"}


# ---- tools --------------------------------------------------------------------------------------------------------
def anle_command():
    """ANLE (.anne) is the lossless sibling of ANCLE in the same repository. Its tool is used once it is built."""
    for c in (ANLE_BIN, str(VMF1_DIR / "anle/build/anle"), str(VMF1_DIR / "ancle/build/anle"), shutil.which("anle") or ""):
        if c and os.access(c, os.X_OK):
            return c
    return None


def available():
    ok_ancle = os.access(ANCLE_BIN, os.X_OK)
    return {
        "ancl": ok_ancle,
        "anne": anle_command() is not None,
        # The vmf1 tool reads ANCLE through libancle.so, which a build of only the ancle target leaves out.
        "vmf1": ok_ancle and (VMF1_DIR / "python/vmf1").is_dir() and (Path(ANCLE_BIN).parent / "libancle.so").exists(),
    }


def _low_priority(cmd):
    pre = []
    if shutil.which("nice"):
        pre += ["nice", "-n", "19"]
    if shutil.which("ionice"):
        pre += ["ionice", "-c", "3"]
    if CPUS and shutil.which("taskset"):
        pre += ["taskset", "-c", CPUS]
    return pre + cmd


def _child_env():
    env = dict(os.environ)
    env["CUDA_VISIBLE_DEVICES"] = ""   # the graphics card stays with whatever else runs on the PC
    env["PYTHONPATH"] = str(VMF1_DIR / "python")
    env["SVT_LOG"] = "1"
    return env


# ---- jobs ---------------------------------------------------------------------------------------------------------
@dataclass
class Job:
    id: str
    format: str
    name: str                 # the visitor's file name, for the download's name only
    options: dict
    address: str
    created: float = field(default_factory=time.time)
    state: str = "waiting"    # waiting, converting, done, failed
    started: float = 0.0
    finished: float = 0.0
    error: str = ""
    size_in: int = 0
    size_out: int = 0
    duration: float = 0.0
    kind: str = ""            # audio or video

    @property
    def folder(self) -> Path:
        return JOBS / self.id

    @property
    def output(self) -> Path:
        return self.folder / ("out" + OUT_EXT[self.format])

    def download_name(self):
        stem = re.sub(r"[^\w.\- ()]+", "_", Path(self.name).stem)[:80].strip(" ._") or "converted"
        return stem + OUT_EXT[self.format]

    def public(self, position=None):
        d = {
            "id": self.id, "format": self.format, "state": self.state, "error": self.error, "name": self.download_name(),
            "size_in": self.size_in, "size_out": self.size_out, "duration": self.duration, "kind": self.kind,
            "created": self.created, "started": self.started, "finished": self.finished,
            "expires": self.created + KEEP_HOURS * 3600, "options": self.options,
        }
        if position is not None:
            d["position"] = position
        return d

    def save(self):
        (self.folder / "job.json").write_text(json.dumps(asdict(self)))


jobs: dict[str, Job] = {}
queue: asyncio.Queue | None = None
waiting: list[str] = []
recent: dict[str, deque] = {}
uploading: set[str] = set()   # addresses sending a file right now
MAX_UPLOADS = 4


def _folder_bytes(p: Path):
    n = 0
    for f in p.rglob("*"):
        try:
            if f.is_file():
                n += f.stat().st_size
        except OSError:
            pass
    return n


def used_bytes():
    return _folder_bytes(JOBS) if JOBS.exists() else 0


def remove_job(job_id):
    jobs.pop(job_id, None)
    if job_id in waiting:
        waiting.remove(job_id)
    shutil.rmtree(JOBS / job_id, ignore_errors=True)


def restore():
    """After a restart: keep finished jobs until they expire, drop the ones that hadn't finished."""
    JOBS.mkdir(parents=True, exist_ok=True)
    for d in JOBS.iterdir():
        try:
            j = Job(**json.loads((d / "job.json").read_text()))
        except Exception:
            shutil.rmtree(d, ignore_errors=True)
            continue
        if j.state in ("done", "failed"):
            jobs[j.id] = j
        else:
            shutil.rmtree(d, ignore_errors=True)


def cleanup():
    now = time.time()
    for j in list(jobs.values()):
        if j.state in ("done", "failed") and now > j.created + KEEP_HOURS * 3600:
            remove_job(j.id)
    for a in list(recent):
        q = recent[a]
        while q and now - q[0] > 3600:
            q.popleft()
        if not q:
            del recent[a]


async def cleaner():
    while True:
        try:
            cleanup()
        except Exception as e:  # never stop cleaning because of one odd folder
            print(f"cleanup: {e}", file=sys.stderr)
        await asyncio.sleep(300)


async def probe(path: Path):
    cmd = _low_priority([FFPROBE, "-v", "error", "-protocol_whitelist", "file", "-show_streams", "-show_format",
                         "-of", "json", str(path)])
    p = await asyncio.create_subprocess_exec(*cmd, stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.DEVNULL,
                                             env=_child_env())
    try:
        out, _ = await asyncio.wait_for(p.communicate(), 30)
    except asyncio.TimeoutError:
        p.kill()
        raise ValueError("This file took too long to read.")
    if p.returncode != 0:
        raise ValueError("This doesn't look like a video or audio file.")
    return json.loads(out or b"{}")


def check_media(info, fmt):
    """Returns (kind, duration, audio stream, video stream) or raises ValueError with a message for the visitor."""
    names = set((info.get("format", {}).get("format_name") or "").split(","))
    if not names & ALLOWED_FORMATS:
        raise ValueError("This kind of file isn't supported. Try MP4, MKV, WebM, MOV, WAV, FLAC, MP3, OGG or M4A.")
    streams = info.get("streams", [])
    audio = next((s for s in streams if s.get("codec_type") == "audio"), None)
    video = next((s for s in streams if s.get("codec_type") == "video"
                  and not (s.get("disposition") or {}).get("attached_pic")), None)
    try:
        dur = float(info.get("format", {}).get("duration") or 0)
    except ValueError:
        dur = 0.0
    if dur <= 0:
        raise ValueError("I couldn't tell how long this file is, so I can't convert it.")
    if fmt in ("ancl", "anne"):
        if not audio:
            raise ValueError("This file has no sound to convert.")
        if dur > AUDIO_MAX_MIN * 60:
            raise ValueError(f"Audio can be up to {AUDIO_MAX_MIN:g} minutes long.")
        return ("video" if video else "audio"), dur, audio, video
    if not video:
        raise ValueError("VMF1 needs a video. For sound alone, choose ANCL or ANNE.")
    if dur > VIDEO_MAX_MIN * 60:
        raise ValueError(f"Videos can be up to {VIDEO_MAX_MIN:g} minutes long.")
    w, h = int(video.get("width") or 0), int(video.get("height") or 0)
    if not (16 <= w <= 7680 and 16 <= h <= 4320):
        raise ValueError("This video's size isn't supported.")
    return "video", dur, audio, video


async def run(cmds, job: Job, log: Path):
    """Runs one command, or two joined by a pipe, at low priority. Raises RuntimeError on failure or timeout."""
    deadline = JOB_TIMEOUT_MIN * 60
    with open(log, "ab") as lf:
        procs = []
        if len(cmds) == 1:
            procs.append(await asyncio.create_subprocess_exec(*_low_priority(cmds[0]), stdin=asyncio.subprocess.DEVNULL,
                                                              stdout=lf, stderr=lf, env=_child_env(), cwd=job.folder,
                                                              start_new_session=True))
        else:
            r, w = os.pipe()
            try:
                procs.append(await asyncio.create_subprocess_exec(*_low_priority(cmds[0]), stdin=asyncio.subprocess.DEVNULL,
                                                                  stdout=w, stderr=lf, env=_child_env(), cwd=job.folder,
                                                                  start_new_session=True))
                procs.append(await asyncio.create_subprocess_exec(*_low_priority(cmds[1]), stdin=r, stdout=lf, stderr=lf,
                                                                  env=_child_env(), cwd=job.folder, start_new_session=True))
            finally:
                os.close(r)
                os.close(w)
        try:
            codes = await asyncio.wait_for(asyncio.gather(*(p.wait() for p in procs)), deadline)
        except asyncio.TimeoutError:
            for p in procs:
                try:
                    os.killpg(p.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
            raise RuntimeError(f"The conversion took longer than {JOB_TIMEOUT_MIN:g} minutes and was stopped.")
        if any(c != 0 for c in codes):
            raise RuntimeError("The conversion failed.")


def commands(job: Job, src: Path, audio, video):
    o = job.options
    out = str(job.output)
    ff = [FFMPEG, "-nostdin", "-hide_banner", "-v", "error", "-protocol_whitelist", "file,pipe", "-threads", str(THREADS)]
    ch = max(1, min(8, int(audio.get("channels") or 2))) if audio else 2
    sr = int(audio.get("sample_rate") or 48000) if audio else 48000
    if job.format == "ancl":
        rate = sr if 8000 <= sr <= 48000 else 48000
        dec = ff + ["-i", str(src), "-map", "0:a:0", "-vn", "-sn", "-dn", "-ac", str(ch), "-ar", str(rate),
                    "-c:a", "pcm_s24le", "-f", "wav", "-"]
        return [dec, [ANCLE_BIN, "encode", "-", out, "-b", str(o["bitrate"])]]
    if job.format == "anne":
        # Lossless: keep the source's rate and up to 24-bit samples.
        dec = ff + ["-i", str(src), "-map", "0:a:0", "-vn", "-sn", "-dn", "-ac", str(ch),
                    "-c:a", "pcm_s24le" if int(audio.get("bits_per_raw_sample") or audio.get("bits_per_sample") or 24) > 16
                    else "pcm_s16le", "-f", "wav", "-"]
        enc = [anle_command(), "encode", "-", out]
        if o.get("level"):
            enc += ["--level", str(o["level"])]
        return [dec, enc]
    # vmf1
    cmd = [VMF1_PYTHON, "-m", "vmf1", "encode", str(src), out, "--video", "av1-sw", "--encoder", "libsvtav1",
           "--preset", str(o["preset"]), "--crf", str(o["crf"])]
    h = int(video.get("height") or 0)
    if h > o["height"]:
        cmd += [f"--scale=-2:{o['height']}"]
    if audio:
        cmd += ["--audio-bitrate", str(o["bitrate"]), "--audio-channels", str(min(ch, 2))]
        if not 8000 <= sr <= 48000:
            cmd += ["--audio-rate", "48000"]
    else:
        cmd += ["--no-audio"]
    return [cmd]


async def convert(job: Job):
    src = job.folder / "input"
    log = job.folder / "log.txt"
    try:
        info = await probe(src)
        job.kind, job.duration, audio, video = check_media(info, job.format)
        if not available()[job.format]:
            raise ValueError(f"{job.format.upper()} isn't available on the converter right now.")
        await run(commands(job, src, audio, video), job, log)
        if not job.output.exists() or job.output.stat().st_size == 0:
            raise RuntimeError("The conversion made no file.")
        job.size_out = job.output.stat().st_size
        job.state = "done"
    except (ValueError, RuntimeError) as e:
        job.state, job.error = "failed", str(e)
    except Exception as e:  # keep the reason in the log, show the visitor a plain message
        with open(log, "a") as lf:
            lf.write(f"converter error: {e!r}\n")
        job.state, job.error = "failed", "Something went wrong while converting."
    finally:
        job.finished = time.time()
        try:
            src.unlink(missing_ok=True)
            if job.state == "failed":
                job.output.unlink(missing_ok=True)
            job.save()
        except OSError:
            pass


async def worker():
    while True:
        job_id = await queue.get()
        if job_id in waiting:
            waiting.remove(job_id)
        job = jobs.get(job_id)
        if job and job.state == "waiting":
            job.state, job.started = "converting", time.time()
            job.save()
            await convert(job)
        queue.task_done()


# ---- web ----------------------------------------------------------------------------------------------------------
@asynccontextmanager
async def lifespan(_app):
    global queue
    queue = asyncio.Queue()
    restore()
    tasks = [asyncio.create_task(worker()), asyncio.create_task(cleaner())]
    yield
    for t in tasks:
        t.cancel()


app = FastAPI(title="HighSaber converter", docs_url=None, redoc_url=None, openapi_url=None, lifespan=lifespan)


def client_address(request: Request):
    # The service listens on 127.0.0.1 only; Cloudflare's tunnel sets CF-Connecting-IP to the visitor's address.
    return request.headers.get("cf-connecting-ip") or (request.client.host if request.client else "unknown")


@app.middleware("http")
async def headers(request: Request, call_next):
    r = await call_next(request)
    r.headers.setdefault("X-Content-Type-Options", "nosniff")
    r.headers.setdefault("Referrer-Policy", "no-referrer")
    r.headers.setdefault("X-Frame-Options", "DENY")
    r.headers.setdefault("Content-Security-Policy",
                         "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; "
                         "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'")
    return r


def _page():
    return FileResponse(HERE / "static/index.html", headers={"Cache-Control": "no-cache"})


@app.get("/")
async def index():
    return _page()


@app.get("/job/{job_id}")
async def job_page(job_id: str):
    return _page()


@app.get("/static/{name}")
async def static(name: str):
    p = (HERE / "static" / name).resolve()
    if p.parent != (HERE / "static").resolve() or not p.is_file():
        raise HTTPException(404)
    return FileResponse(p, headers={"Cache-Control": "public, max-age=3600"})


@app.get("/robots.txt")
async def robots():
    return Response("User-agent: *\nAllow: /$\nDisallow: /job/\nDisallow: /api/\n", media_type="text/plain")


@app.get("/health")
async def health():
    return {"ok": True}


@app.get("/api/info")
async def api_info():
    return {
        "formats": available(), "max_mb": MAX_UPLOAD_MB, "keep_hours": KEEP_HOURS, "audio_minutes": AUDIO_MAX_MIN,
        "video_minutes": VIDEO_MAX_MIN, "per_hour": PER_ADDRESS_HOUR, "ancl_bitrates": ANCL_BITRATES,
        "video_heights": VIDEO_HEIGHTS, "waiting": len(waiting),
    }


def _int(q, name, default, lo, hi):
    try:
        v = int(q.get(name, default))
    except ValueError:
        raise HTTPException(400, f"{name} must be a whole number")
    if not lo <= v <= hi:
        raise HTTPException(400, f"{name} must be from {lo} to {hi}")
    return v


def parse_options(fmt, q):
    if fmt == "ancl":
        b = _int(q, "bitrate", 128, 32, 512)
        if b not in ANCL_BITRATES:
            raise HTTPException(400, "Choose one of the listed bitrates.")
        return {"bitrate": b}
    if fmt == "anne":
        return {"level": _int(q, "level", 0, 0, 9)}
    h = _int(q, "height", 720, 144, 2160)
    if h not in VIDEO_HEIGHTS:
        raise HTTPException(400, "Choose one of the listed sizes.")
    b = _int(q, "bitrate", 128, 32, 512)
    if b not in ANCL_BITRATES:
        raise HTTPException(400, "Choose one of the listed bitrates.")
    return {"height": h, "crf": _int(q, "crf", 35, 20, 55), "preset": _int(q, "preset", 10, 8, 12), "bitrate": b}


def _refuse(code, message):
    return JSONResponse({"error": message}, status_code=code)


@app.post("/api/jobs")
async def create_job(request: Request):
    q = request.query_params
    fmt = q.get("format", "")
    if fmt not in OUT_EXT:
        return _refuse(400, "Choose ANCL, ANNE or VMF1.")
    if not available()[fmt]:
        return _refuse(503, f"{fmt.upper()} isn't available on the converter right now.")
    options = parse_options(fmt, q)
    name = (q.get("name") or "file")[:200]

    try:
        length = int(request.headers.get("content-length") or -1)
    except ValueError:
        length = -1
    if length > MAX_BYTES:
        return _refuse(413, f"Files can be up to {MAX_UPLOAD_MB} MB.")
    if length == 0:
        return _refuse(400, "The file is empty.")

    address = client_address(request)
    cleanup()
    hour = recent.setdefault(address, deque())
    if len(hour) >= PER_ADDRESS_HOUR:
        return _refuse(429, f"You can convert {PER_ADDRESS_HOUR} files an hour. Try again a little later.")
    if any(j.address == address and j.state in ("waiting", "converting") for j in jobs.values()):
        return _refuse(429, "Your last file is still being converted. Wait for it to finish first.")
    if len(waiting) >= QUEUE_MAX:
        return _refuse(503, "The converter is busy right now. Try again in a few minutes.")
    if used_bytes() + MAX_BYTES > MAX_GB * 1024 ** 3 or shutil.disk_usage(DATA).free < MIN_FREE_GB * 1024 ** 3:
        return _refuse(503, "The converter is out of room right now. Try again in a few hours.")

    if address in uploading:
        return _refuse(429, "You're already sending a file. Wait for it to finish first.")
    if len(uploading) >= MAX_UPLOADS:
        return _refuse(503, "The converter is busy right now. Try again in a few minutes.")
    uploading.add(address)
    try:
        return await _receive(request, fmt, name, options, address, hour)
    finally:
        uploading.discard(address)


async def _receive(request, fmt, name, options, address, hour):
    job = Job(id=secrets.token_urlsafe(12), format=fmt, name=name, options=options, address=address)
    job.folder.mkdir(parents=True)
    src = job.folder / "input"
    total = 0
    try:
        with open(src, "wb") as f:
            async for chunk in request.stream():
                total += len(chunk)
                if total > MAX_BYTES:
                    raise OverflowError
                f.write(chunk)
    except OverflowError:
        shutil.rmtree(job.folder, ignore_errors=True)
        return _refuse(413, f"Files can be up to {MAX_UPLOAD_MB} MB.")
    except Exception:
        shutil.rmtree(job.folder, ignore_errors=True)
        return _refuse(400, "The upload didn't finish.")
    if total == 0:
        shutil.rmtree(job.folder, ignore_errors=True)
        return _refuse(400, "The file is empty.")
    hour.append(time.time())  # every finished upload counts, also one that turns out not to be media

    # Check it before it takes a place in the queue, so a wrong file is answered at once.
    try:
        info = await probe(src)
        job.kind, job.duration, _, _ = check_media(info, fmt)
    except ValueError as e:
        shutil.rmtree(job.folder, ignore_errors=True)
        return _refuse(415, str(e))

    job.size_in = total
    jobs[job.id] = job
    job.save()
    waiting.append(job.id)
    queue.put_nowait(job.id)
    return job.public(position=len(waiting))


@app.get("/api/jobs/{job_id}")
async def get_job(job_id: str):
    job = jobs.get(job_id)
    if not job:
        raise HTTPException(404, "This conversion doesn't exist, or its file has been deleted.")
    pos = waiting.index(job_id) + 1 if job_id in waiting else None
    return job.public(position=pos)


@app.get("/api/jobs/{job_id}/download")
async def download(job_id: str):
    job = jobs.get(job_id)
    if not job or job.state != "done" or not job.output.exists():
        raise HTTPException(404, "This file isn't there. Files are deleted a few hours after they were made.")
    return FileResponse(job.output, media_type="application/octet-stream", filename=job.download_name(),
                        headers={"Cache-Control": "private, no-store"})


@app.delete("/api/jobs/{job_id}")
async def delete_job(job_id: str):
    """Lets the visitor delete their file straight away. The id is the only key, as for the download."""
    job = jobs.get(job_id)
    if not job:
        raise HTTPException(404)
    if job.state == "converting":
        return _refuse(409, "It's being converted. You can delete it once it's done.")
    remove_job(job_id)
    return {"deleted": True}


def main():
    import uvicorn
    host = _env("CONVERTER_HOST", "127.0.0.1")
    port = _env("CONVERTER_PORT", 7495, int)
    uvicorn.run(app, host=host, port=port, log_level="warning", proxy_headers=False, server_header=False,
                limit_concurrency=64, timeout_keep_alive=10)


if __name__ == "__main__":
    main()
