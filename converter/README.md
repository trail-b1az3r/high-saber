# HighSaber converter

The site at `converter.highsaber.ing`: visitors upload a video or an audio file and get back

| format | what | made by |
|---|---|---|
| `.ancl` | lossy audio, ANCLE at 48 to 320 kbit/s | `ancle encode` from [trail-b1az3r/vmf1](https://github.com/trail-b1az3r/vmf1) |
| `.anne` | lossless audio, or nearly lossless at levels 3, 6 and 9 (at most 6.35 % smaller), ANLE | `anle encode` from the same repository |
| `.vmf1` | video: AV1 (SVT-AV1, software) with ANCLE sound, up to 480p, 720p or 1080p | `python3 -m vmf1 encode` |

A video given for ANCL or ANNE gives its sound. The page offers a format only while its tool is built
(`ancle/build/ancle` and `libancle.so`, `anle/build/anle`); `deploy.sh` builds all three.

## How it keeps the PC free

- One conversion at a time, on the processor only (`CUDA_VISIBLE_DEVICES` empty, software AV1), at
  `nice 19` and idle disk priority, on two cores (`CONVERTER_CPUS`), with at most 2 GB of memory
  (3 GB hard limit) and two cores' worth of time (the systemd unit).
- A job is stopped after 45 minutes.

## Limits

| setting (environment) | default | |
|---|---|---|
| `CONVERTER_MAX_MB` | 95 | biggest upload. Cloudflare's free plan takes 100 MB per request |
| `CONVERTER_AUDIO_MINUTES`, `CONVERTER_VIDEO_MINUTES` | 30, 5 | longest file |
| `CONVERTER_PER_HOUR` | 6 | uploads an internet address may send in an hour; it can have one file waiting or converting at a time |
| `CONVERTER_QUEUE` | 6 | files waiting, everyone together; 4 uploads at once at most |
| `CONVERTER_KEEP_HOURS` | 6 | every file is deleted this long after it was uploaded (like the replayer's `/artifact` videos). The upload itself is deleted as soon as it's converted |
| `CONVERTER_MAX_GB`, `CONVERTER_MIN_FREE_GB` | 8, 20 | uploads stop while the jobs take more than this, or the disk has less free |
| `CONVERTER_TIMEOUT_MINUTES` | 45 | |
| `CONVERTER_CPUS`, `CONVERTER_THREADS` | (unit: `6,7`), 2 | cores for `taskset`, and ffmpeg's threads |
| `CONVERTER_PORT`, `CONVERTER_HOST` | 7495, 127.0.0.1 | keep it on 127.0.0.1: it trusts `CF-Connecting-IP`, which only Cloudflare's tunnel should set |
| `VMF1_DIR` | `~/.local/lib/highsaber-converter/vmf1` | a built checkout of the vmf1 repository |
| `ANLE_BIN`, `ANCLE_BIN` | found in `VMF1_DIR` | |

Uploads are checked with ffprobe before they take a place in the queue: only real audio and video
container formats are accepted (no playlists, concat lists or image sequences), so a file can't make
ffmpeg read other files of the PC or the network. Download links are random and work only for the job.

## Running it

Needs Python with `fastapi` and `uvicorn` (Arch: `python-fastapi`, `uvicorn`), ffmpeg with libsvtav1,
CMake, Ninja and a C++ compiler, which HighSaber's PC already has.

```bash
converter/deploy.sh                       # copies the app, gets and builds vmf1, starts highsaber-converter.service
journalctl --user -u highsaber-converter -f
```

Then add `converter.highsaber.ing` → `http://127.0.0.1:7495` to the tunnel (see `docs/HOSTING.md`).

Tests (need a built vmf1 checkout):

```bash
VMF1_DIR=~/.local/lib/highsaber-converter/vmf1 python3 -m pytest converter/test_converter.py -q
```
