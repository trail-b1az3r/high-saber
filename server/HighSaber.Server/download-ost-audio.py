#!/usr/bin/env python3
"""Fetch BeatSaver playlist maps and extract only base-game OST OGG audio.

No Beat Saber account, player ID, BeatSaver login, or third-party Python package is used.
The playlist is only a source of map archives; Info.dat song names are matched against
this server's gamesongs.json and the output filename is the canonical OST song name.
"""
from __future__ import annotations

import argparse
import io
import json
import re
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path

API = "https://api.beatsaver.com"
USER_AGENT = "HighSaber-OST-Audio/1.0"
MAX_ARCHIVE = 100 * 1024 * 1024


def request(url: str, *, binary: bool = False):
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept": "application/json"})
    with urllib.request.urlopen(req, timeout=45) as response:
        data = response.read(MAX_ARCHIVE + 1 if binary else 16 * 1024 * 1024)
    if len(data) > MAX_ARCHIVE:
        raise ValueError(f"Response too large: {url}")
    return data if binary else json.loads(data)


def normalized(value: str) -> str:
    value = unicodedata.normalize("NFKD", value).casefold()
    return "".join(ch for ch in value if ch.isalnum())


def playlist_maps(playlist_id: str):
    page = 0
    seen = set()
    while True:
        url = f"{API}/playlists/id/{urllib.parse.quote(playlist_id)}/{page}"
        payload = request(url)
        entries = payload.get("songs") or payload.get("maps") or []
        if isinstance(entries, dict):
            entries = entries.get("docs") or entries.get("songs") or []
        if not entries:
            break
        fresh = 0
        for entry in entries:
            # BeatSaver wraps each playlist entry as {"map": {...}, "order": n}
            if isinstance(entry.get("map"), dict):
                entry = entry["map"]
            key = entry.get("key") or entry.get("id") or entry.get("mapId")
            if key and str(key) not in seen:
                seen.add(str(key))
                fresh += 1
                yield str(key)
        if fresh == 0 or len(entries) < 50:
            break
        page += 1
        time.sleep(0.2)


def map_details(key: str):
    payload = request(f"{API}/maps/id/{urllib.parse.quote(key)}")
    versions = payload.get("versions") or []
    if not versions:
        raise ValueError(f"BeatSaver map {key} has no downloadable version")
    version = versions[0]
    return version.get("downloadURL") or version.get("downloadUrl"), payload


def read_info(archive: zipfile.ZipFile):
    candidates = [n for n in archive.namelist() if Path(n).name.casefold() == "info.dat"]
    if not candidates:
        raise ValueError("map archive has no Info.dat")
    # Prefer the shallowest Info.dat when an archive contains nested folders.
    info_name = min(candidates, key=lambda n: n.count("/"))
    info = json.loads(archive.read(info_name).decode("utf-8-sig"))
    song_name = info.get("_songName") or info.get("songName")
    audio_name = info.get("_songFilename") or info.get("songFilename")
    if not song_name:
        song = info.get("song") or {}
        song_name = song.get("title") or song.get("songName")
        audio = info.get("audio") or {}
        audio_name = audio_name or audio.get("songFilename")
    return str(song_name or "").strip(), str(audio_name or "").strip(), info_name.rpartition("/")[0]


def extract_ogg(zip_bytes: bytes, expected_name: str):
    with zipfile.ZipFile(io.BytesIO(zip_bytes)) as archive:
        song_name, audio_name, folder = read_info(archive)
        if normalized(song_name) != normalized(expected_name):
            raise ValueError(f"Info.dat name mismatch: {song_name!r}")
        names = archive.namelist()
        if audio_name:
            wanted = f"{folder}/{audio_name}" if folder else audio_name
            matches = [n for n in names if n.casefold() == wanted.casefold()]
        else:
            matches = []
        if not matches:
            oggs = [n for n in names if n.casefold().endswith(".ogg") and not n.endswith("/")]
            if not oggs:
                raise ValueError("map archive contains no .ogg audio")
            matches = [max(oggs, key=lambda n: archive.getinfo(n).file_size)]
        audio_path = matches[0]
        if Path(audio_path).name.startswith(".") or ".." in Path(audio_path).parts:
            raise ValueError("unsafe audio path")
        return archive.read(audio_path)


def main():
    parser = argparse.ArgumentParser(description="Extract only OST audio from BeatSaver playlists.")
    parser.add_argument("playlist_ids", nargs="*", help="BeatSaver playlist IDs (default: 170642)")
    parser.add_argument("--catalog", type=Path, default=Path(__file__).with_name("gamesongs.json"))
    parser.add_argument("--output", type=Path, default=Path(__file__).resolve().parents[2] / "gamesongs-audio")
    parser.add_argument("--force", action="store_true", help="replace existing song-name OGG files")
    parser.add_argument("--map", dest="map_keys", action="append", default=[], metavar="KEY",
                        help="also read a single BeatSaver map by its key (repeatable)")
    args = parser.parse_args()
    playlist_ids = args.playlist_ids or ([] if args.map_keys else ["170642"])

    catalog = json.loads(args.catalog.read_text(encoding="utf-8"))
    ost_by_name = {
        normalized(song["name"]): song["name"]
        for song in catalog
        if (pack := str(song.get("pack", "")).strip().casefold()).startswith("ost ") or pack == "extras"
    }
    if not ost_by_name:
        raise SystemExit(f"No OST entries found in {args.catalog}")

    args.output.mkdir(parents=True, exist_ok=True)
    downloaded = set()
    extracted = skipped = failed = 0

    sources = [(f"Playlist {p}", p) for p in playlist_ids] + ([("Maps", None)] if args.map_keys else [])
    for label, playlist_id in sources:
        print(label)
        try:
            keys = list(playlist_maps(playlist_id)) if playlist_id else list(args.map_keys)
        except Exception as exc:
            print(f"  ERROR reading playlist: {exc}", file=sys.stderr)
            failed += 1
            continue
        print(f"  {len(keys)} map(s)")
        for key in keys:
            if key in downloaded:
                continue
            downloaded.add(key)
            try:
                download_url, _ = map_details(key)
                if not download_url:
                    raise ValueError("BeatSaver did not provide a download URL")
                zip_bytes = request(download_url, binary=True)
                # Read metadata first; non-OST and unknown names never reach the output folder.
                with zipfile.ZipFile(io.BytesIO(zip_bytes)) as archive:
                    song_name, _, _ = read_info(archive)
                canonical = ost_by_name.get(normalized(song_name))
                if not canonical:
                    skipped += 1
                    continue
                target = args.output / f"{canonical}.ogg"
                if target.exists() and not args.force:
                    skipped += 1
                    continue
                audio = extract_ogg(zip_bytes, canonical)
                temp = target.with_suffix(".ogg.tmp")
                temp.write_bytes(audio)
                temp.replace(target)
                extracted += 1
                print(f"  SAVED {target.name}")
            except (urllib.error.URLError, TimeoutError, zipfile.BadZipFile, KeyError, ValueError, json.JSONDecodeError) as exc:
                failed += 1
                print(f"  FAILED {key}: {exc}", file=sys.stderr)
            time.sleep(0.2)

    print(f"Done: {extracted} extracted, {skipped} skipped (not OST/already present), {failed} failed.")
    print(f"Audio directory: {args.output.resolve()}")
    return 1 if failed else 0


if __name__ == "__main__":
    raise SystemExit(main())
