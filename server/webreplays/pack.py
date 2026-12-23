"""Copies what the built viewer needs, without test files, previews and formats no current browser reads."""
import pathlib, shutil, sys

source, icons, out = map(pathlib.Path, sys.argv[1:])
here = pathlib.Path(__file__).parent
skip = ("assets/test.zip", "assets/raw/", "assets/webfonts/", "assets/img/sshot.jpg", "assets/img/preview.png", "assets/img/mstile-")
if out.exists():
    shutil.rmtree(out)


def add(file, name):
    target = out / name
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(file, target)


add(source / "index.html", "index.html")
add(source / "vendor/aframe-master.min.js", "vendor/aframe-master.min.js")
for folder in ("assets", "build"):
    for file in (source / folder).rglob("*"):
        name = file.relative_to(source).as_posix()
        if file.is_file() and file.suffix != ".map" and not name.startswith(skip):
            add(file, name)
add(icons / "css/all.min.css", "assets/fontawesome/css/all.min.css")
add(icons / "LICENSE.txt", "assets/fontawesome/LICENSE.txt")
for font in (icons / "webfonts").glob("*.woff2"):
    add(font, "assets/fontawesome/webfonts/" + font.name)
add(source / "LICENSE", "LICENSE.txt")
commit = (here / "COMMIT").read_text().strip()
(out / "SOURCE.txt").write_text(f"""BeatSaber Web Replays, the WebGL replay viewer of BeatLeader.
Licence: MIT, in LICENSE.txt next to this file.

Its source:
https://github.com/BeatLeader/BeatSaber-Web-Replays/tree/{commit}

HighSaber's changes to it, as a patch for that commit:

{(here / 'highsaber.patch').read_text()}""")
