"""Tests for what carry_ost.py makes of a level once it has read it. Reading the game's own files needs them, so that part is tried
with `carry_ost.py inspect` on a Quest. Run: python3 -m pytest carry-ost -q"""
import io
import json
import wave

import carry_ost as c


def tone_wav(seconds=0.2, rate=44100):
    buffer = io.BytesIO()
    with wave.open(buffer, "wb") as out:
        out.setnchannels(2)
        out.setsampwidth(2)
        out.setframerate(rate)
        out.writeframes(b"\x00\x01" * 2 * int(rate * seconds))
    return buffer.getvalue()


def level(**overrides):
    fields = dict(
        level_id="Flameblade", title="Flameblade", sub_title="", author="Jaroslav Beck", level_author="Freeek",
        bpm=150, lufs=-9.5, duration=200, preview_start=40, preview_duration=10,
        environments=["PrismEnvironment", "GlassDesertEnvironment"],
        color_schemes=[{"useOverride": True, "colorSchemeName": "Prism", "saberAColor": "FF0000FF"}],
        difficulties=[
            c.Difficulty("Standard", "Expert", 0, 0, 18, 0, ["Freeek"], [], b'{"version":"4.0.0"}', b'{"version":"4.0.0","l":1}'),
            c.Difficulty("Standard", "ExpertPlus", 0, -1, 19, 0.5, ["Freeek"], [], b'{"version":"4.0.0","x":1}', b'{"version":"4.0.0","l":1}'),
            c.Difficulty("360Degree", "Normal", 1, 5, 12, 0, ["Freeek"], [], b'{"version":"4.0.0"}', b'{"version":"4.0.0","l":2}'),
            c.Difficulty("Standard", "Easy", 0, 0, 10, 0),  # in the preview but without data: left out
        ],
        audio_data=b'{"version":"4.0.0","songSampleCount":8820,"songFrequency":44100}',
        song=("Flameblade.wav", tone_wav()),
        cover=b"\x89PNG fake",
    )
    fields.update(overrides)
    return c.Level(**fields)


def test_only_cube_and_prism_change():
    names, changes = c.changed_environments(["CubeEnvironment", "PrismEnvironment", "GlassDesertEnvironment", "ColliderEnvironment"], "ColliderEnvironment")
    assert names == ["ColliderEnvironment", "ColliderEnvironment", "GlassDesertEnvironment", "ColliderEnvironment"]
    assert changes == {"CubeEnvironment": "ColliderEnvironment", "PrismEnvironment": "ColliderEnvironment"}


def test_a_level_becomes_a_songcore_folder(tmp_path):
    folder = tmp_path / "01 Flameblade"
    changes = c.write_level(level(), folder, "ColliderEnvironment", {"pack": "OST 9", "order": 1})
    assert changes == {"PrismEnvironment": "ColliderEnvironment"}

    info = json.loads((folder / "Info.dat").read_text())
    assert info["version"] == "4.0.1"
    assert info["environmentNames"] == ["ColliderEnvironment", "GlassDesertEnvironment"]
    assert info["audio"]["songFilename"] == "song.ogg" and info["audio"]["bpm"] == 150
    assert (folder / "song.ogg").read_bytes()[:4] == b"OggS"
    assert (folder / info["audio"]["audioDataFilename"]).exists()

    beatmaps = {(b["characteristic"], b["difficulty"]): b for b in info["difficultyBeatmaps"]}
    assert set(beatmaps) == {("Standard", "Expert"), ("Standard", "ExpertPlus"), ("360Degree", "Normal")}
    # Difficulties that share a light show share its file
    assert beatmaps[("Standard", "Expert")]["lightshowDataFilename"] == beatmaps[("Standard", "ExpertPlus")]["lightshowDataFilename"]
    assert beatmaps[("360Degree", "Normal")]["lightshowDataFilename"] != beatmaps[("Standard", "Expert")]["lightshowDataFilename"]
    # A color scheme index past the end means the environment's own colors
    assert beatmaps[("360Degree", "Normal")]["beatmapColorSchemeIdx"] == -1
    for b in beatmaps.values():
        assert (folder / b["beatmapDataFilename"]).exists() and (folder / b["lightshowDataFilename"]).exists()
    carried = info["customData"]["highsaberCarried"]
    assert carried["levelID"] == "Flameblade" and carried["environmentsChanged"] == changes


def test_packs_are_found_by_any_of_their_names():
    ost8 = {"_packID": "OstVol8", "_packName": "Original Soundtrack Vol. 8", "_shortPackName": "OST 8"}
    ost9 = {"_packID": "OstVol9", "_packName": "Original Soundtrack Vol. 9", "_shortPackName": ""}
    ost18 = {"_packID": "OstVol18", "_packName": "Original Soundtrack Vol. 18", "_shortPackName": "OST 18"}
    assert c.pack_matches(ost8, "OST 8")
    assert c.pack_matches(ost9, "OST 9")
    assert not c.pack_matches(ost18, "OST 8")
    assert not c.pack_matches(ost8, "OST 9")
    ost7 = {"_packID": "OstVol7", "_packName": "Original Soundtrack Vol. 7", "_shortPackName": "OST 7"}
    assert c.pack_before("OST 8", [ost9, ost8, ost7]) == "OstVol7"
    assert c.pack_before("OST 1", [ost8]) is None


def test_colors_are_hex_with_alpha():
    assert c.color_hex({"r": 1, "g": 0.5, "b": 0, "a": 1}) == "FF8000FF"
    scheme = c.color_scheme({"_colorScheme": {"_colorSchemeId": "Cube", "_saberAColor": {"r": 0, "g": 0, "b": 1, "a": 1}}, "_overrideNotes": True})
    assert scheme == {"useOverride": True, "colorSchemeName": "Cube", "saberAColor": "0000FFFF"}


def test_versions_compare_by_number():
    assert c.version_tuple("1.47.0_38915") > c.version_tuple("1.40.8_7379")
    assert c.version_tuple("1.40.10") > c.version_tuple("1.40.8")
