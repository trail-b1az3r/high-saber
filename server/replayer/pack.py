"""Copies the built viewer without what only BeatLeader's own hosting uses, and compresses its code: the server sends it as it is."""
import pathlib, shutil, sys
from concurrent.futures import ThreadPoolExecutor
import brotli

build, out, licence, here = map(pathlib.Path, sys.argv[1:])
# Fonts for link previews, test pages and examples
skip = ("assets/fonts/card/", "examples/", "embed-test.html", "overlay-test.html")
if out.exists():
    shutil.rmtree(out)


def add(file):
    name = file.relative_to(build).as_posix()
    if not file.is_file() or name.startswith(skip):
        return
    target = out / name
    target.parent.mkdir(parents=True, exist_ok=True)
    if name.startswith("_app/immutable/") and file.suffix != ".gz":
        (out / (name + ".br")).write_bytes(brotli.compress(file.read_bytes(), quality=11))
    else:
        shutil.copyfile(file, target)


with ThreadPoolExecutor() as pool:
    list(pool.map(add, build.rglob("*")))
shutil.copyfile(licence, out / "LICENSE.txt")
commit = (here / "COMMIT").read_text().strip()
(out / "SOURCE.txt").write_text(f"""BeatLeader Replayer, the web replay viewer of BeatLeader.
Licence: GNU General Public License 3.0 or later, in LICENSE.txt next to this file.

HighSaber runs it from this folder. Its source:
https://github.com/BeatLeader/BeatLeader-Replayer/tree/{commit}
https://github.com/BeatLeader/BeatLeader-Replayer/archive/{commit}.tar.gz

HighSaber's changes to it, under the same licence, as a patch for that commit:

{(here / 'highsaber.patch').read_text()}
How it is built from that:

{(here / 'build.sh').read_text()}
""")
