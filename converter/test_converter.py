"""Tests for the converter. They need ffmpeg (with libsvtav1) and a built vmf1 checkout:

    VMF1_DIR=/path/to/vmf1 python3 -m pytest converter/test_converter.py -q
"""
import importlib
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

import pytest

HERE = Path(__file__).resolve().parent
VMF1 = os.environ.get("VMF1_DIR", "")
pytestmark = pytest.mark.skipif(not (VMF1 and Path(VMF1, "ancle/build/ancle").exists()),
                                reason="set VMF1_DIR to a built vmf1 checkout")


@pytest.fixture()
def conv(tmp_path, monkeypatch):
    monkeypatch.setenv("CONVERTER_DATA", str(tmp_path / "data"))
    monkeypatch.setenv("CONVERTER_PER_HOUR", "100")
    monkeypatch.setenv("CONVERTER_MIN_FREE_GB", "0")
    monkeypatch.setenv("CONVERTER_MAX_MB", "5")
    monkeypatch.setenv("CONVERTER_VIDEO_MINUTES", "0.2")
    sys.path.insert(0, str(HERE))
    import converter
    converter = importlib.reload(converter)
    from fastapi.testclient import TestClient
    with TestClient(converter.app) as c:
        yield converter, c


def media(tmp_path, name, args):
    p = tmp_path / name
    subprocess.run(["ffmpeg", "-v", "error", "-y", *args, str(p)], check=True)
    return p


def song(tmp_path, seconds=3, rate=44100):
    return media(tmp_path, "song.flac", ["-f", "lavfi", "-i", f"sine=frequency=330:sample_rate={rate}", "-f", "lavfi", "-i",
                                         f"sine=frequency=550:sample_rate={rate}", "-filter_complex", "amerge=inputs=2",
                                         "-t", str(seconds)])


def clip(tmp_path, seconds=2, size="1280x720"):
    return media(tmp_path, "clip.mp4", ["-f", "lavfi", "-i", f"testsrc2=size={size}:rate=24", "-f", "lavfi", "-i",
                                        "sine=frequency=440:sample_rate=48000", "-t", str(seconds), "-c:v", "libx264",
                                        "-preset", "ultrafast", "-c:a", "aac", "-shortest"])


def start(c, path, **q):
    q.setdefault("name", path.name)
    return c.post("/api/jobs", params=q, content=path.read_bytes(), headers={"cf-connecting-ip": q.pop("ip", "1.2.3.4")})


def wait(c, job_id, seconds=120):
    t = time.time()
    while time.time() - t < seconds:
        j = c.get(f"/api/jobs/{job_id}").json()
        if j["state"] in ("done", "failed"):
            return j
        time.sleep(0.3)
    raise AssertionError("timed out")


def test_page_and_info(conv):
    _, c = conv
    r = c.get("/")
    assert r.status_code == 200 and "Converter" in r.text
    assert "default-src 'self'" in r.headers["content-security-policy"]
    i = c.get("/api/info").json()
    assert i["formats"]["ancl"] and i["formats"]["vmf1"]
    assert c.get("/static/../converter.py").status_code == 404


def test_audio_to_ancl(conv, tmp_path):
    m, c = conv
    r = start(c, song(tmp_path), format="ancl", bitrate=96)
    assert r.status_code == 200, r.text
    j = wait(c, r.json()["id"])
    assert j["state"] == "done", j
    d = c.get(f"/api/jobs/{j['id']}/download")
    assert d.status_code == 200 and len(d.content) > 100
    assert 'filename="song.ancl"' in d.headers["content-disposition"]
    out = tmp_path / "x.ancl"
    out.write_bytes(d.content)
    info = subprocess.run([m.ANCLE_BIN, "info", str(out)], capture_output=True, text=True)
    assert info.returncode == 0 and "2 (" in info.stdout and "44100" in info.stdout
    assert not (m.JOBS / j["id"] / "input").exists()  # the upload is gone once converted


def test_video_to_vmf1_and_its_sound_to_ancl(conv, tmp_path):
    m, c = conv
    v = clip(tmp_path)
    r = start(c, v, format="vmf1", height=480, crf=40, bitrate=64)
    assert r.status_code == 200, r.text
    j = wait(c, r.json()["id"], 300)
    assert j["state"] == "done", (j, (m.JOBS / j["id"] / "log.txt").read_text())
    out = tmp_path / "x.vmf1"
    out.write_bytes(c.get(f"/api/jobs/{j['id']}/download").content)
    env = dict(os.environ, PYTHONPATH=str(Path(VMF1, "python")))
    info = subprocess.run([sys.executable, "-m", "vmf1", "info", str(out)], capture_output=True, text=True, env=env)
    assert "AV1 854x480" in info.stdout and "ANCLE" in info.stdout, info.stdout + info.stderr
    r = start(c, v, format="ancl", bitrate=64, ip="5.6.7.8")
    assert wait(c, r.json()["id"])["state"] == "done"


def test_refusals(conv, tmp_path):
    m, c = conv
    junk = tmp_path / "junk.bin"
    junk.write_bytes(os.urandom(4000))
    assert start(c, junk, format="ancl").status_code == 415
    playlist = tmp_path / "list.m3u8"
    playlist.write_text("#EXTM3U\n#EXTINF:1,\n/etc/hostname\n")
    assert start(c, playlist, format="ancl").status_code == 415
    assert start(c, song(tmp_path), format="vmf1").status_code == 415           # no picture
    assert start(c, clip(tmp_path, 15, "160x90"), format="vmf1").status_code == 415      # longer than 0.2 minutes
    assert start(c, song(tmp_path), format="ancl", bitrate=100).status_code == 400
    assert start(c, song(tmp_path), format="mp3").status_code == 400
    big = tmp_path / "big.wav"
    big.write_bytes(b"\0" * (6 * 1024 * 1024))
    assert start(c, big, format="ancl").status_code == 413
    assert c.get("/api/jobs/nope").status_code == 404
    assert not any(m.JOBS.iterdir())  # nothing refused is kept


def test_one_job_at_a_time_per_address_and_hourly_limit(conv, tmp_path, monkeypatch):
    m, c = conv
    s = song(tmp_path, 20)
    first = start(c, s, format="ancl", ip="9.9.9.9")
    assert first.status_code == 200
    second = start(c, s, format="ancl", ip="9.9.9.9")
    assert second.status_code in (200, 429)  # 200 only when the first one already finished
    wait(c, first.json()["id"])
    monkeypatch.setattr(m, "PER_ADDRESS_HOUR", 1)
    m.recent.clear()
    assert start(c, s, format="ancl", ip="8.8.8.8").status_code == 200
    time.sleep(0.1)
    r = start(c, s, format="ancl", ip="8.8.8.8")
    assert r.status_code == 429


def test_expiry_and_delete(conv, tmp_path, monkeypatch):
    m, c = conv
    j = wait(c, start(c, song(tmp_path), format="ancl").json()["id"])
    assert c.delete(f"/api/jobs/{j['id']}").json() == {"deleted": True}
    assert c.get(f"/api/jobs/{j['id']}/download").status_code == 404
    j = wait(c, start(c, song(tmp_path), format="ancl", ip="7.7.7.7").json()["id"])
    m.jobs[j["id"]].created -= m.KEEP_HOURS * 3600 + 1
    m.cleanup()
    assert c.get(f"/api/jobs/{j['id']}").status_code == 404
    assert not (m.JOBS / j["id"]).exists()


def test_restart_keeps_finished_files(conv, tmp_path):
    m, c = conv
    j = wait(c, start(c, song(tmp_path), format="ancl").json()["id"])
    m.jobs.clear()
    m.restore()
    assert m.jobs[j["id"]].state == "done"


@pytest.mark.skipif(not (VMF1 and Path(VMF1, "anle/build/anle").exists()), reason="ANLE not built")
def test_audio_to_anne_lossless_and_level_9(conv, tmp_path):
    m, c = conv
    assert c.get("/api/info").json()["formats"]["anne"]
    src = song(tmp_path, 3, 48000)
    ref = tmp_path / "ref.wav"
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(src), "-c:a", "pcm_s16le", str(ref)], check=True)
    sizes = {}
    for level, ip in ((0, "1.1.1.1"), (9, "2.2.2.2")):
        j = wait(c, start(c, src, format="anne", level=level, ip=ip).json()["id"])
        assert j["state"] == "done", (j, (m.JOBS / j["id"] / "log.txt").read_text())
        out = tmp_path / f"x{level}.anne"
        out.write_bytes(c.get(f"/api/jobs/{j['id']}/download").content)
        sizes[level] = out.stat().st_size
        if level == 0:  # decodes back to exactly the source's samples
            dec = tmp_path / "dec.wav"
            subprocess.run([m.anle_command(), "decode", str(out), str(dec)], check=True, capture_output=True)
            a = subprocess.run(["ffmpeg", "-v", "error", "-i", str(ref), "-f", "s16le", "-"], capture_output=True).stdout
            b = subprocess.run(["ffmpeg", "-v", "error", "-i", str(dec), "-f", "s16le", "-"], capture_output=True).stdout
            assert a == b
    assert sizes[9] <= sizes[0]
