#!/usr/bin/env python3
"""Carries built-in music packs (OST 8 and OST 9 by default) from a newer Beat Saber on the Quest to 1.40.8.

    carry_ost.py save       # while the Quest is on the newer version: copies the packs, converts them, leaves them on the Quest
    carry_ost.py install    # if the Quest is on 1.40.8 already: puts what save kept on the PC straight onto it
    carry_ost.py inspect    # only lists what the game files hold, to see why a pack wasn't found

`save` reads the game's APK and OBB over adb, takes each level's beatmaps, light shows, audio data, song, cover and info out of
the Unity files, changes only the environment (Cube and Prism become 1.40.8's Collider) and writes them as SongCore levels
(Info.dat 4.0.1). They stay on the PC in ~/.local/share/highsaber/carry-ost/<game version>, and go to the Quest's
`ModsBeforeSunday/Carried/OST 8 and 9` with the Carried Packs mod. When Mods Before Sunday next mods 1.40.8, it puts the
levels where the mod finds them and installs the mod, which shows each pack in OST and Extras right after OST 7.

Nothing leaves the PC and the Quest: the songs and maps belong to the game.

Needs adb, ffmpeg, and Python with UnityPy (and its fmod_toolkit, Pillow and texture2ddecoder).
"""
from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Iterable, Iterator

PACKAGE = "com.beatgames.beatsaber"
TARGET_VERSION = "1.40.8_7379"
QUEST_CARRIED = "/sdcard/ModsBeforeSunday/Carried"
QUEST_PACKS = f"/sdcard/ModData/{PACKAGE}/Mods/SongCore/CustomLevels/Carried packs"
HERE = Path(__file__).resolve().parent
DATA = Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local/share")) / "highsaber/carry-ost"
CACHE = Path(os.environ.get("XDG_CACHE_HOME", Path.home() / ".cache")) / "highsaber/carry-ost"

CHARACTERISTICS = {"Standard", "OneSaber", "NoArrows", "360Degree", "90Degree", "Legacy", "Lawless", "Lightshow"}
DIFFICULTIES = ["Easy", "Normal", "Hard", "Expert", "ExpertPlus"]
# Environments that 1.40.8 doesn't have, and what takes their place. Matched against the serialized name, any case.
REPLACED_ENVIRONMENTS = re.compile(r"cube|prism|grid", re.I)
COLLIDER_FALLBACK = "ColliderEnvironment"
LEVEL_CLASSES = {"BeatmapLevelSO", "BeatmapLevelPackSO", "BeatmapLevelDataSO", "EnvironmentInfoSO",
                 "BeatmapCharacteristicSO", "ColorSchemeSO", "BeatmapLevelCollectionSO", "PackDefinitionSO"}


def say(*parts: Any) -> None:
    print(*parts, flush=True)


# ---------------------------------------------------------------------------------------------------- the Quest, over adb

def adb(*args: str, check: bool = True, capture: bool = True) -> str:
    result = subprocess.run(["adb", *args], capture_output=capture, text=True)
    if check and result.returncode != 0:
        raise SystemExit(f"adb {' '.join(args)} failed: {(result.stderr or result.stdout).strip()}")
    return (result.stdout or "").strip()


def quest_game_version() -> str:
    devices = [line for line in adb("devices").splitlines()[1:] if line.strip().endswith("device")]
    if not devices:
        raise SystemExit("No Quest on adb. Plug it in, allow USB debugging in the headset, and close the Mods Before Sunday tab "
                         "(it holds the Quest while it's open).")
    if len(devices) > 1:
        raise SystemExit("More than one device on adb: keep only the Quest plugged in.")
    dump = adb("shell", "dumpsys", "package", PACKAGE)
    name = re.search(r"versionName=(\S+)", dump)
    if not name:
        raise SystemExit("Beat Saber isn't installed on the Quest.")
    return name.group(1)


def version_tuple(version: str) -> tuple[int, ...]:
    return tuple(int(part) for part in re.findall(r"\d+", version.split("_")[0]))


def pull_game(version: str) -> list[Path]:
    """The APKs and OBBs of the installed game, copied to the PC once per version."""
    to = CACHE / version / "raw"
    to.mkdir(parents=True, exist_ok=True)
    remote = [line.removeprefix("package:") for line in adb("shell", "pm", "path", PACKAGE).splitlines() if line.startswith("package:")]
    obb_dir = f"/sdcard/Android/obb/{PACKAGE}"
    obbs = adb("shell", f"ls -1 {obb_dir} 2>/dev/null", check=False).splitlines()
    remote += [f"{obb_dir}/{name.strip()}" for name in obbs if name.strip().endswith(".obb")]
    files = []
    for path in remote:
        local = to / Path(path).name
        size = adb("shell", "stat", "-c", "%s", path)
        if not local.exists() or str(local.stat().st_size) != size:
            say(f"Copying {Path(path).name} from the Quest ({int(size) / 1e6:.0f} MB)")
            adb("pull", path, str(local), capture=False)
        files.append(local)
    return files


def unpack(archives: Iterable[Path], to: Path) -> Path:
    """Takes the assets folder out of the APKs and OBBs, once. Returns the folder they went to."""
    done = to / ".unpacked"
    if done.exists():
        return to
    to.mkdir(parents=True, exist_ok=True)
    for archive in archives:
        with zipfile.ZipFile(archive) as zip_file:
            for entry in zip_file.infolist():
                name = entry.filename
                if entry.is_dir() or not (name.startswith("assets/") or name.startswith("lib/arm64-v8a/libil2cpp.so")):
                    continue
                target = (to / name).resolve()
                if to.resolve() not in target.parents:
                    continue  # a path that would leave the folder
                target.parent.mkdir(parents=True, exist_ok=True)
                with zip_file.open(entry) as source, open(target, "wb") as sink:
                    shutil.copyfileobj(source, sink, 1 << 20)
    done.touch()
    return to


# ---------------------------------------------------------------------------------------------------- reading Unity files

UNITY_MAGICS = (b"UnityFS", b"UnityWeb", b"UnityRaw", b"UnityArchive")
SKIPPED_SUFFIXES = {".so", ".json", ".xml", ".txt", ".png", ".jpg", ".ttf", ".otf", ".dex", ".properties", ".dat", ".config", ".hash"}


def is_unity_file(path: Path) -> bool:
    if path.suffix.lower() in {".ress", ".resource"}:
        return True  # what textures and sounds of the game's own files are in
    if path.suffix.lower() in SKIPPED_SUFFIXES:
        return False
    with open(path, "rb") as file:
        head = file.read(48)
    if head.startswith(UNITY_MAGICS):
        return True
    # A serialized file (level0, sharedassets0.assets, ...): its header has the metadata size, file size and version
    if len(head) >= 20:
        version = int.from_bytes(head[8:12], "big")
        return 9 <= version <= 30
    return False


def is_level_data_path(path: Path) -> bool:
    return "beatmaplevelsdata" in str(path).lower().replace("_", "")


def norm(text: str) -> str:
    return re.sub(r"[^a-z0-9]", "", text.lower())


def is_pptr(value: Any) -> bool:
    return isinstance(value, dict) and "m_PathID" in value and "m_FileID" in value


class Game:
    """The Unity files of one game version, with the helpers that follow references between them."""

    def __init__(self, root: Path, typetree: bool = True) -> None:
        import UnityPy  # noqa: imported here so that `--help` and the tests work without it

        self.root = root
        self.env = UnityPy.Environment()
        self._dicts: dict[tuple[int, int], dict] = {}
        self._classes: dict[tuple[int, int], str] = {}
        self._files: list[Path] = []
        self.level_data_files = [path for path in self._walk() if is_level_data_path(path)]
        for path in self._walk():
            if not is_level_data_path(path):
                self._load(path)
        if typetree:
            self._typetree_generator()

    def _walk(self) -> Iterator[Path]:
        for path in sorted(self.root.rglob("*")):
            if path.is_file() and is_unity_file(path):
                yield path

    def _load(self, path: Path) -> None:
        try:
            self.env.load_file(str(path))
            self._files.append(path)
        except Exception as error:  # a file that isn't Unity's after all
            say(f"  skipped {path.relative_to(self.root)}: {error}")

    def load_level_data(self, level_ids: Iterable[str]) -> None:
        """Loads only the level data bundles whose file name names one of the levels, or all of them if none does."""
        wanted = {norm(level_id) for level_id in level_ids}
        matched = [path for path in self.level_data_files if any(w and w in norm(path.name) for w in wanted)]
        for path in matched or self.level_data_files:
            self._load(path)

    def _typetree_generator(self) -> None:
        """Without type trees (the game's own files have none), MonoBehaviours can be read with the game's il2cpp metadata."""
        il2cpp = next(self.root.rglob("libil2cpp.so"), None)
        metadata = next(self.root.rglob("global-metadata.dat"), None)
        if not il2cpp or not metadata:
            return
        try:
            from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
            unity_version = next((f.unity_version for f in self._serialized_files() if f.unity_version[:1].isdigit()
                                  and not f.unity_version.startswith("0")), "2022.3.33f1")
            generator = TypeTreeGenerator(unity_version)
            generator.load_il2cpp(il2cpp.read_bytes(), metadata.read_bytes())
            self.env.typetree_generator = generator
        except ImportError:
            pass  # only needed when a bundle has no type trees; `inspect` says when that happens
        except Exception as error:
            say(f"  the il2cpp type trees couldn't be made: {error}")

    # --- objects

    def objects(self) -> Iterator[Any]:
        yield from self.env.objects

    def class_of(self, obj: Any) -> str:
        key = (id(obj.assets_file), obj.path_id)
        if key in self._classes:
            return self._classes[key]
        name = obj.type.name
        if name == "MonoBehaviour":
            try:
                head = obj.parse_monobehaviour_head()
                script = head.m_Script.deref_parse_as_object()
                name = script.m_ClassName
            except Exception:
                name = "MonoBehaviour"
        self._classes[key] = name
        return name

    def tree(self, obj: Any) -> dict:
        key = (id(obj.assets_file), obj.path_id)
        if key not in self._dicts:
            self._dicts[key] = obj.read_typetree()
        return self._dicts[key]

    def deref(self, owner: Any, pptr: Any) -> Any:
        """The object that a {m_FileID, m_PathID} of `owner`'s file points to, or None."""
        if not is_pptr(pptr) or not pptr["m_PathID"]:
            return None
        assets_file = owner.assets_file
        file_id = pptr["m_FileID"]
        if file_id:
            try:
                external = assets_file.externals[file_id - 1]
            except IndexError:
                return None
            name = external.path.split("/")[-1].lower()
            assets_file = self._file_named(name)
            if assets_file is None:
                return None
        return assets_file.objects.get(pptr["m_PathID"])

    def _file_named(self, name: str) -> Any:
        cab = self.env.get_cab(name) if hasattr(self.env, "get_cab") else None
        if cab is not None and hasattr(cab, "objects"):
            return cab
        for assets_file in self._serialized_files():
            if assets_file.name.split("/")[-1].lower() == name:
                return assets_file
        return None

    def _serialized_files(self) -> Iterator[Any]:
        stack = list(self.env.files.values())
        while stack:
            file = stack.pop()
            if hasattr(file, "objects") and hasattr(file, "externals"):
                yield file
            if hasattr(file, "files"):
                stack.extend(file.files.values())

    unreadable = 0

    def of_class(self, *names: str) -> Iterator[tuple[Any, dict]]:
        for obj in self.objects():
            if obj.type.name != "MonoBehaviour":
                continue
            if self.class_of(obj) in names:
                try:
                    yield obj, self.tree(obj)
                except Exception as error:
                    self.unreadable += 1
                    if self.unreadable <= 3:
                        say(f"  couldn't read {self.class_of(obj)} {obj.path_id}: {error}")

    def no_type_trees(self) -> str:
        return ("Some of the game's objects have no type trees, and reading them needs TypeTreeGeneratorAPI: "
                "python3 -m pip install --user TypeTreeGeneratorAPI") if self.unreadable else ""


# ---------------------------------------------------------------------------------------------------- what a level is made of

@dataclass
class Difficulty:
    characteristic: str
    difficulty: str
    environment_idx: int = 0
    color_scheme_idx: int = -1
    njs: float = 0.0
    offset: float = 0.0
    mappers: list[str] = field(default_factory=list)
    lighters: list[str] = field(default_factory=list)
    beatmap: bytes | None = None
    lightshow: bytes | None = None


@dataclass
class Level:
    level_id: str
    title: str
    sub_title: str
    author: str
    level_author: str
    bpm: float
    lufs: float
    duration: float
    preview_start: float
    preview_duration: float
    environments: list[str]
    color_schemes: list[dict]
    difficulties: list[Difficulty]
    audio_data: bytes | None = None
    song: tuple[str, bytes] | None = None  # file name (its type), contents
    cover: bytes | None = None  # PNG


@dataclass
class Pack:
    pack_id: str
    name: str
    short_name: str
    levels: list[Level]
    cover: bytes | None = None


def text_bytes(game: Game, owner: Any, pptr: Any) -> bytes | None:
    """A TextAsset's contents, unpacked if gzip'd."""
    obj = game.deref(owner, pptr)
    if obj is None:
        return None
    script = obj.read().m_Script
    data = script.encode("utf-8", "surrogateescape") if isinstance(script, str) else bytes(script)
    if data[:2] == b"\x1f\x8b":
        data = gzip.decompress(data)
    return data


def color_hex(color: Any) -> str | None:
    if not isinstance(color, dict) or not {"r", "g", "b"} <= color.keys():
        return None
    channels = [color["r"], color["g"], color["b"], color.get("a", 1.0)]
    return "".join(f"{max(0, min(255, round(float(c) * 255))):02X}" for c in channels)


def find_key(tree: Any, key: str, depth: int = 4) -> Any:
    """The first value named `key` in nested dicts, as serialized classes wrap each other."""
    if depth < 0:
        return None
    if isinstance(tree, dict):
        if key in tree:
            return tree[key]
        for value in tree.values():
            found = find_key(value, key, depth - 1)
            if found is not None:
                return found
    return None


def color_scheme(entry: dict) -> dict:
    """A level's color scheme as Info.dat 4 has it."""
    scheme: dict[str, Any] = {}
    name = find_key(entry, "_colorSchemeId") or find_key(entry, "_colorSchemeNameLocalizationKey") or ""
    override_notes = find_key(entry, "_overrideNotes")
    override_lights = find_key(entry, "_overrideLights")
    scheme["useOverride"] = bool(override_notes if override_notes is not None else True) or bool(override_lights)
    scheme["colorSchemeName"] = name
    for key in ("saberAColor", "saberBColor", "obstaclesColor", "environmentColor0", "environmentColor1",
                "environmentColorW", "environmentColor0Boost", "environmentColor1Boost", "environmentColorWBoost"):
        value = color_hex(find_key(entry, f"_{key}"))
        if value:
            scheme[key] = value
    return scheme


def environment_name(game: Game, owner: Any, value: Any) -> str | None:
    if isinstance(value, str):
        return value
    if is_pptr(value):
        obj = game.deref(owner, value)
        if obj is None:
            return None
        tree = game.tree(obj)
        return tree.get("_serializedName") or tree.get("m_Name")
    if isinstance(value, dict):
        for inner in value.values():
            name = environment_name(game, owner, inner)
            if name:
                return name
    return None


def sprite_png(game: Game, owner: Any, pptr: Any) -> bytes | None:
    obj = game.deref(owner, pptr)
    if obj is None:
        return None
    import io

    image = obj.read().image
    buffer = io.BytesIO()
    image.save(buffer, format="PNG")
    return buffer.getvalue()


def audio_clip(game: Game, owner: Any, pptr: Any) -> tuple[str, bytes] | None:
    obj = game.deref(owner, pptr)
    if obj is None:
        return None
    samples = obj.read().samples
    if not samples:
        return None
    name, data = next(iter(samples.items()))
    return name, data


def level_data_for(game: Game, level_id: str) -> tuple[Any, dict] | None:
    """A level's BeatmapLevelDataSO: named after it, or in the bundle named after it."""
    wanted = norm(level_id)
    candidates = list(game.of_class("BeatmapLevelDataSO"))
    for obj, tree in candidates:
        if norm(tree.get("m_Name", "")).startswith(wanted):
            return obj, tree
    for obj, tree in candidates:
        parent = getattr(obj.assets_file, "parent", None)
        if wanted in norm(getattr(obj.assets_file, "name", "")) or wanted in norm(str(getattr(parent, "name", ""))):
            return obj, tree
    return None


def read_level(game: Game, obj: Any, tree: dict) -> Level:
    level_id = tree["_levelID"]
    environments = [environment_name(game, obj, entry) or COLLIDER_FALLBACK for entry in tree.get("_environmentNames") or []]
    if not environments:
        first = environment_name(game, obj, tree.get("_environmentName"))
        environments = [first] if first else []
        side = environment_name(game, obj, tree.get("_allDirectionsEnvironmentName"))
        if side and side not in environments:
            environments.append(side)

    mappers = list(tree.get("_allMappers") or []) or ([tree["_levelAuthorName"]] if tree.get("_levelAuthorName") else [])
    lighters = list(tree.get("_allLighters") or [])
    difficulties: list[Difficulty] = []
    for beatmap_set in tree.get("_previewDifficultyBeatmapSets") or []:
        characteristic_obj = game.deref(obj, beatmap_set.get("_beatmapCharacteristic"))
        characteristic = game.tree(characteristic_obj).get("_serializedName") if characteristic_obj else None
        characteristic = characteristic or beatmap_set.get("_beatmapCharacteristicSerializedName") or "Standard"
        for beatmap in beatmap_set.get("_previewDifficultyBeatmaps") or []:
            difficulties.append(Difficulty(
                characteristic=characteristic,
                difficulty=DIFFICULTIES[int(beatmap.get("_difficulty", 0))],
                environment_idx=int(beatmap.get("_environmentNameIdx", 0)),
                color_scheme_idx=int(beatmap.get("_beatmapColorSchemeIdx", -1)),
                njs=float(beatmap.get("_noteJumpMovementSpeed", 0)),
                offset=float(beatmap.get("_noteJumpStartBeatOffset", 0)),
                mappers=mappers,
                lighters=lighters,
            ))

    level = Level(
        level_id=level_id,
        title=tree.get("_songName", level_id),
        sub_title=tree.get("_songSubName", ""),
        author=tree.get("_songAuthorName", ""),
        level_author=tree.get("_levelAuthorName", ""),
        bpm=float(tree.get("_beatsPerMinute", 0)),
        lufs=float(tree.get("_integratedLufs", 0)),
        duration=float(tree.get("_songDuration", 0)),
        preview_start=float(tree.get("_previewStartTime", 0)),
        preview_duration=float(tree.get("_previewDuration", 10)),
        environments=environments,
        color_schemes=[color_scheme(entry) for entry in tree.get("_colorSchemes") or []],
        difficulties=difficulties,
    )
    level.cover = sprite_png(game, obj, tree.get("_coverImage"))

    found = level_data_for(game, level_id)
    if found is None:
        raise LookupError(f"no level data for {level_id}")
    data_obj, data = found
    level.audio_data = text_bytes(game, data_obj, data.get("_audioDataAsset"))
    level.song = audio_clip(game, data_obj, data.get("_audioClip"))
    if level.song is None:  # an addressable reference instead of a direct one: the clip is next to the data
        clips = [o for o in data_obj.assets_file.objects.values() if o.type.name == "AudioClip"]
        if len(clips) == 1:
            samples = clips[0].read().samples
            level.song = next(iter(samples.items())) if samples else None
    by_key = {(d.characteristic, d.difficulty): d for d in difficulties}
    for beatmap_set in data.get("_difficultyBeatmapSets") or []:
        characteristic = beatmap_set.get("_beatmapCharacteristicSerializedName", "Standard")
        for beatmap in beatmap_set.get("_difficultyBeatmaps") or []:
            key = (characteristic, DIFFICULTIES[int(beatmap.get("_difficulty", 0))])
            difficulty = by_key.get(key)
            if difficulty is None:  # in the data but not in the preview: still a difficulty
                difficulty = Difficulty(characteristic=key[0], difficulty=key[1], mappers=mappers, lighters=lighters)
                difficulties.append(difficulty)
                by_key[key] = difficulty
            difficulty.beatmap = text_bytes(game, data_obj, beatmap.get("_beatmapAsset"))
            difficulty.lightshow = text_bytes(game, data_obj, beatmap.get("_lightshowAsset"))
    return level


def levels_of(game: Game, pack_obj: Any, pack_tree: dict) -> list[tuple[Any, dict]]:
    """The BeatmapLevelSOs a pack points to, in its order, following any collection object in between."""
    found: list[tuple[Any, dict]] = []
    seen: set[int] = set()

    def visit(owner: Any, value: Any, depth: int) -> None:
        if depth > 4:
            return
        if is_pptr(value):
            obj = game.deref(owner, value)
            if obj is None or obj.type.name != "MonoBehaviour" or obj.path_id in seen:
                return
            seen.add(obj.path_id)
            tree = game.tree(obj)
            if "_levelID" in tree:
                found.append((obj, tree))
            else:
                visit(obj, tree, depth + 1)
        elif isinstance(value, dict):
            for key, inner in value.items():
                if key not in ("m_Script", "m_GameObject", "_coverImage", "_smallCoverImage"):
                    visit(owner, inner, depth)
        elif isinstance(value, list):
            for inner in value:
                visit(owner, inner, depth)

    visit(pack_obj, pack_tree.get("_beatmapLevelCollection", pack_tree), 0)
    return found


def pack_matches(tree: dict, wanted: str) -> bool:
    """`OST 8` matches a pack called OST 8, Original Soundtrack Vol. 8 or with the ID OstVol8."""
    number = re.search(r"(\d+)\s*$", wanted)
    names = [tree.get("_shortPackName", ""), tree.get("_packName", ""), tree.get("_packID", "")]
    if any(norm(name) == norm(wanted) for name in names):
        return True
    if number and re.search(r"ost|soundtrack", wanted, re.I):
        n = number.group(1)
        return any(re.search(rf"(ost|soundtrack|vol)\D*0*{n}$", name, re.I) for name in names)
    return False


def find_packs(game: Game, wanted: list[str]) -> tuple[list[tuple[Any, dict]], list[dict]]:
    packs = list(game.of_class("BeatmapLevelPackSO"))
    chosen = []
    for name in wanted:
        match = next(((obj, tree) for obj, tree in packs if pack_matches(tree, name)), None)
        if match is None:
            names = ", ".join(t.get("_shortPackName") or t.get("_packID", "?") for _, t in packs) or "none"
            raise SystemExit(f"{name} isn't among the game's packs ({names}). {game.no_type_trees()}".strip())
        chosen.append(match)
    return chosen, [tree for _, tree in packs]


def pack_before(short_name: str, packs: list[dict]) -> str | None:
    """The ID of the pack one number down: OST 7's for OST 8. The mod puts a pack right after it."""
    number = re.search(r"(\d+)\s*$", short_name)
    if not number or int(number.group(1)) < 2:
        return None
    before = re.sub(r"\d+\s*$", str(int(number.group(1)) - 1), short_name)
    return next((tree.get("_packID") for tree in packs if pack_matches(tree, before)), None)


def collider_name(game: Game) -> str:
    for _, tree in game.of_class("EnvironmentInfoSO"):
        name = tree.get("_serializedName", "")
        if "collider" in name.lower():
            return name
    return COLLIDER_FALLBACK


# ---------------------------------------------------------------------------------------------------- writing SongCore levels

def safe_name(text: str) -> str:
    return re.sub(r'[<>:"/\\|?*\x00-\x1f]', "", text).strip().rstrip(".") or "level"


def changed_environments(environments: list[str], collider: str) -> tuple[list[str], dict[str, str]]:
    """Only the environments that 1.40.8 lacks change, each to Collider."""
    changes = {}
    result = []
    for name in environments:
        if REPLACED_ENVIRONMENTS.search(name):
            changes[name] = collider
            result.append(collider)
        else:
            result.append(name)
    return result, changes


def info_dat(level: Level, files: dict[tuple[str, str], tuple[str, str]], song_file: str, audio_file: str,
             environments: list[str], carried: dict) -> dict:
    """Info.dat 4.0.1 for a level. `files` has each difficulty's beatmap and light show file names."""
    beatmaps = []
    for d in level.difficulties:
        if (d.characteristic, d.difficulty) not in files:
            continue
        beatmap_file, lightshow_file = files[(d.characteristic, d.difficulty)]
        beatmaps.append({
            "characteristic": d.characteristic,
            "difficulty": d.difficulty,
            "beatmapAuthors": {"mappers": d.mappers, "lighters": d.lighters},
            "environmentNameIdx": d.environment_idx if d.environment_idx < len(environments) else 0,
            "beatmapColorSchemeIdx": d.color_scheme_idx if d.color_scheme_idx < len(level.color_schemes) else -1,
            "noteJumpMovementSpeed": d.njs,
            "noteJumpStartBeatOffset": d.offset,
            "beatmapDataFilename": beatmap_file,
            "lightshowDataFilename": lightshow_file,
        })
    return {
        "version": "4.0.1",
        "song": {"title": level.title, "subTitle": level.sub_title, "author": level.author},
        "audio": {
            "songFilename": song_file,
            "songDuration": level.duration,
            "audioDataFilename": audio_file,
            "bpm": level.bpm,
            "lufs": level.lufs,
            "previewStartTime": level.preview_start,
            "previewDuration": level.preview_duration,
        },
        "songPreviewFilename": song_file,
        "coverImageFilename": "cover.png" if level.cover else "",
        "environmentNames": environments or [COLLIDER_FALLBACK],
        "colorSchemes": level.color_schemes,
        "difficultyBeatmaps": beatmaps,
        "customData": {"highsaberCarried": carried},
    }


def to_ogg(name: str, data: bytes, to: Path) -> None:
    if name.lower().endswith(".ogg"):
        to.write_bytes(data)
        return
    with tempfile.TemporaryDirectory() as tmp:
        source = Path(tmp) / f"source{Path(name).suffix or '.wav'}"
        source.write_bytes(data)
        # Same sample rate and length, so the audio data's sample counts stay right
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(source), "-c:a", "libvorbis", "-q:a", "8", "-f", "ogg", str(to)], check=True)


def write_level(level: Level, folder: Path, collider: str, carried: dict) -> dict[str, str]:
    """Writes one level as a SongCore folder. Returns the environments it changed."""
    if folder.exists():
        shutil.rmtree(folder)
    folder.mkdir(parents=True)
    if level.song is None:
        raise LookupError(f"no song for {level.level_id}")
    to_ogg(level.song[0], level.song[1], folder / "song.ogg")
    audio_file = ""
    if level.audio_data:
        audio_file = "AudioData.audio.dat"
        (folder / audio_file).write_bytes(level.audio_data)
    if level.cover:
        (folder / "cover.png").write_bytes(level.cover)

    files: dict[tuple[str, str], tuple[str, str]] = {}
    lightshows: dict[str, str] = {}  # sha1 -> file, as difficulties often share one
    for d in level.difficulties:
        if not d.beatmap:
            continue
        beatmap_file = f"{d.characteristic}{d.difficulty}.beatmap.dat"
        (folder / beatmap_file).write_bytes(d.beatmap)
        lightshow_file = ""
        if d.lightshow:
            digest = hashlib.sha1(d.lightshow).hexdigest()
            if digest not in lightshows:
                lightshows[digest] = f"Lightshow{'' if not lightshows else len(lightshows) + 1}.lightshow.dat"
                (folder / lightshows[digest]).write_bytes(d.lightshow)
            lightshow_file = lightshows[digest]
        files[(d.characteristic, d.difficulty)] = (beatmap_file, lightshow_file)
    if not files:
        raise LookupError(f"no beatmaps for {level.level_id}")

    environments, changes = changed_environments(level.environments, collider)
    carried = {**carried, "levelID": level.level_id, "environmentsChanged": changes}
    info = info_dat(level, files, "song.ogg", audio_file, environments, carried)
    (folder / "Info.dat").write_text(json.dumps(info, indent=2, ensure_ascii=False), encoding="utf-8")
    return changes


def packs_json(packs: list[dict]) -> dict:
    return {"version": 1, "packs": packs}


def save(args: argparse.Namespace) -> None:
    if args.source:
        version = args.game_version or "unknown"
        root = source_root(Path(args.source), version)
    else:
        version = quest_game_version()
        if version_tuple(version) <= version_tuple(TARGET_VERSION):
            raise SystemExit(f"The Quest has Beat Saber {version}, which has no {' or '.join(args.packs)}. "
                             "Update it (or reinstall it from the store) first, then run this again before downgrading.")
        root = unpack(pull_game(version), CACHE / version / "assets")

    say(f"Reading Beat Saber {version}'s files")
    game = Game(root)
    chosen, all_packs = find_packs(game, args.packs)
    level_trees = [levels_of(game, obj, tree) for obj, tree in chosen]
    game.load_level_data(tree["_levelID"] for levels in level_trees for _, tree in levels)
    collider = collider_name(game)

    out = Path(args.out) if args.out else DATA / version
    levels_dir = out / "Levels"
    levels_dir.mkdir(parents=True, exist_ok=True)
    packs = []
    previous = None
    for (pack_obj, pack_tree), levels in zip(chosen, level_trees):
        short = pack_tree.get("_shortPackName") or pack_tree.get("_packName")
        folder = levels_dir / safe_name(short)
        if folder.exists():
            shutil.rmtree(folder)
        folder.mkdir(parents=True)
        cover = sprite_png(game, pack_obj, pack_tree.get("_coverImage"))
        if cover:
            (folder / "cover.png").write_bytes(cover)
        pack_id = pack_tree.get("_packID", norm(short))
        after = previous or pack_before(short, all_packs)
        say(f"{short}: {len(levels)} levels")
        for n, (obj, tree) in enumerate(levels, 1):
            level = read_level(game, obj, tree)
            changes = write_level(level, folder / f"{n:02d} {safe_name(level.title)}", collider,
                                  {"pack": short, "packID": pack_id, "order": n, "fromVersion": version})
            change_text = ", ".join(f"{a} → {b}" for a, b in changes.items()) or "environment kept"
            say(f"  {n:02d} {level.title}: {sum(1 for d in level.difficulties if d.beatmap)} difficulties, {change_text}")
        packs.append({"id": pack_id, "carriedID": f"custom_levelPack_HighSaber_{pack_id}", "name": pack_tree.get("_packName", short),
                      "shortName": short, "folder": folder.name, "cover": "cover.png" if cover else "", "after": after})
        previous = pack_id
    (levels_dir / "packs.json").write_text(json.dumps(packs_json(packs), indent=2, ensure_ascii=False), encoding="utf-8")
    (out / "carried.json").write_text(json.dumps({
        "name": " and ".join(p["shortName"] for p in packs), "for": [TARGET_VERSION], "from": version, "packs": [p["shortName"] for p in packs],
    }, indent=2, ensure_ascii=False), encoding="utf-8")
    say(f"Kept on the PC in {out}")

    if args.source or args.no_stage:
        return
    stage(out)


def qmod() -> Path:
    built = HERE / "mod" / "CarriedPacks.qmod"
    if not built.exists():
        say("Building the Carried Packs mod")
        subprocess.run(["bash", str(HERE / "mod" / "build.sh")], check=True)
    return built


def stage(out: Path) -> None:
    """Leaves the levels and the mod on the Quest, where Mods Before Sunday takes them when it mods 1.40.8."""
    carried = json.loads((out / "carried.json").read_text(encoding="utf-8"))
    remote = f"{QUEST_CARRIED}/{carried['name']}"
    mod = qmod()
    adb("shell", "rm", "-rf", remote)
    adb("shell", "mkdir", "-p", f"{remote}/Mods")
    adb("push", str(out / "Levels"), f"{remote}/", capture=False)
    adb("push", str(mod), f"{remote}/Mods/{mod.name}", capture=False)
    adb("push", str(out / "carried.json"), f"{remote}/carried.json")
    say(f"On the Quest in {remote}. The next time Mods Before Sunday mods {TARGET_VERSION.split('_')[0]}, it puts them in.")
    adb("kill-server", check=False)


def install(args: argparse.Namespace) -> None:
    """For a Quest on 1.40.8 already: puts the kept levels where the mod reads them, and the mod where Scotland2 loads it."""
    version = quest_game_version()
    if version_tuple(version) != version_tuple(TARGET_VERSION):
        raise SystemExit(f"The Quest has Beat Saber {version}, not {TARGET_VERSION.split('_')[0]}.")
    kept = sorted(DATA.glob("*/carried.json"), key=lambda p: p.stat().st_mtime)
    if not kept:
        raise SystemExit("Nothing kept yet: run `save` while the Quest is on the newer version.")
    out = kept[-1].parent
    for pack in json.loads((out / "Levels" / "packs.json").read_text(encoding="utf-8"))["packs"]:
        adb("shell", "rm", "-rf", f"{QUEST_PACKS}/{pack['folder']}")
    adb("shell", "mkdir", "-p", QUEST_PACKS)
    adb("push", f"{out / 'Levels'}/.", f"{QUEST_PACKS}/", capture=False)
    mod = qmod()
    say(f"Levels are in {QUEST_PACKS}. Install {mod} with Mods Before Sunday (drag it onto the page), then start the game.")
    adb("kill-server", check=False)


def source_root(source: Path, version: str) -> Path:
    """A folder with the game's APKs and OBBs is unpacked first; any other folder is taken as unpacked already."""
    archives = [p for p in source.iterdir() if p.suffix in {".apk", ".obb"}]
    return unpack(archives, CACHE / version / "assets") if archives else source


def inspect(args: argparse.Namespace) -> None:
    if args.source:
        root = source_root(Path(args.source), "unknown")
    else:
        version = quest_game_version()
        root = unpack(pull_game(version), CACHE / version / "assets")
    game = Game(root)
    counts: dict[str, int] = {}
    for obj in game.objects():
        counts[game.class_of(obj)] = counts.get(game.class_of(obj), 0) + 1
    for name in sorted(LEVEL_CLASSES):
        say(f"{name}: {counts.get(name, 0)}")
    for _, tree in game.of_class("BeatmapLevelPackSO"):
        say(f"  pack {tree.get('_packID')}: {tree.get('_packName')} ({tree.get('_shortPackName')})")
    say(f"level data bundles: {len(game.level_data_files)}")
    if game.no_type_trees():
        say(game.no_type_trees())
    if args.dump:
        for name in LEVEL_CLASSES:
            for obj, tree in game.of_class(name):
                say(json.dumps({"class": name, "path_id": obj.path_id, "file": obj.assets_file.name, "tree": tree}, default=str)[:4000])
                break


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    sub = parser.add_subparsers(dest="command", required=True)
    save_parser = sub.add_parser("save", help="copy and convert the packs while the Quest is on the newer version")
    save_parser.add_argument("--packs", nargs="+", default=["OST 8", "OST 9"])
    save_parser.add_argument("--source", help="a folder with the game's APK and OBB, or their unpacked files, instead of the Quest")
    save_parser.add_argument("--game-version", help="the version those files are, with --source")
    save_parser.add_argument("--out", help=f"where to keep them (default {DATA}/<version>)")
    save_parser.add_argument("--no-stage", action="store_true", help="keep them on the PC only")
    save_parser.set_defaults(run=save)
    install_parser = sub.add_parser("install", help="put the kept packs on a Quest that is on 1.40.8 already")
    install_parser.set_defaults(run=install)
    inspect_parser = sub.add_parser("inspect", help="list what the game files hold")
    inspect_parser.add_argument("--source")
    inspect_parser.add_argument("--dump", action="store_true", help="also print one object of each kind")
    inspect_parser.set_defaults(run=inspect)
    args = parser.parse_args(argv)
    args.run(args)


if __name__ == "__main__":
    main()
