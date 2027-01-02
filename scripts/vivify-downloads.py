#!/usr/bin/env python3
"""Puts the newest Vivify in a server's Downloads folder, from Vivify's own releases, as it isn't part of this repository.
vivify-downloads.py FOLDER INSTALLED: when GitHub can't be reached, the files in INSTALLED stay in use. Never stops a release."""
import hashlib, json, pathlib, re, shutil, sys, urllib.request

LATEST = "https://api.github.com/repos/trail-b1az3r/vivify-quest/releases/latest"
FILE = re.compile(r"Vivify(-Lite)?-v(\d+\.\d+\.\d+)(?:-bs(\d+\.\d+\.\d+))?\.qmod")
# Game versions whose Vivify isn't on the site for now, Lite included
HELD = {"1.45.3", "1.47.0"}


def get(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "HighSaber"}), timeout=60) as answer:
        return answer.read()


def newest():
    """Name on the site and contents of each file. Files that name no game version are for 1.40.8."""
    files = {}
    for asset in json.loads(get(LATEST))["assets"]:
        if match := FILE.fullmatch(asset["name"]):
            lite, version, game = match.groups()
            if (game or "1.40.8") in HELD:
                continue
            data = get(asset["browser_download_url"])
            if "sha256:" + hashlib.sha256(data).hexdigest() != asset["digest"]:
                raise ValueError(f"{asset['name']} is damaged")
            files[f"Vivify{lite or ''}-{version}-{game or '1.40.8'}.qmod"] = data
    if not files:
        raise ValueError("the newest release has no Vivify")
    return files


folder, installed = map(pathlib.Path, sys.argv[1:3])
folder.mkdir(exist_ok=True)
try:
    for name, data in newest().items():
        (folder / name).write_bytes(data)
        print("Downloads:", name)
except Exception as error:
    print("Vivify stays as it is:", error, file=sys.stderr)
    for file in folder.glob("Vivify-*.qmod"):
        file.unlink()
    for file in installed.glob("Vivify-*.qmod"):
        if not any(file.name.endswith(f"-{game}.qmod") for game in HELD):
            shutil.copy2(file, folder)
