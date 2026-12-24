# License

HighSaber's own code is under [LGPL 3.0](LICENSE-LGPL-3.0), apart from the parts below. That covers the server, the mod, the tools and the tests. LGPL 3.0 builds on [GPL 3.0](LICENSE-GPL-3.0), so that text is here as well.

## Under MIT

These are under [MIT](LICENSE-MIT):

| Part | |
|---|---|
| `server/HighSaber.Server/wwwroot`, apart from `hyperviewer`, `replayer` and `mbs` | The website |
| `server/HighSaber.Server/Ratings` | The scoring algorithm: pp, star ratings, patterns, stamina, modifiers and pauses |

## Under GPL 3.0

They contain or build on code that is under GPL 3.0.

| Part | Why |
|---|---|
| `server/HighSaber.Server/wwwroot/hyperviewer`, apart from `naga` and `bcdec`, and `server/arcviewer` | HyperViewer uses [ArcViewer](https://github.com/AllPoland/ArcViewer)'s notes, walls and environments, with shaders and rules after ArcViewer's, and arcs after [BeatLeader-Replayer](https://github.com/BeatLeader/BeatLeader-Replayer)'s |
| `server/HighSaber.Server/wwwroot/replayer` and `server/replayer` | [BeatLeader-Replayer](https://github.com/BeatLeader/BeatLeader-Replayer) and the changes made to it. GPL 3.0 or later |
| `server/HighSaber.Server/wwwroot/icons/beatleader-replay.svg` | An icon of [beatleader-website](https://github.com/BeatLeader/beatleader-website) |

The website shows both viewers in frames of their own.

## Under AGPL 3.0

| Part | Why |
|---|---|
| `mbs` and `server/HighSaber.Server/wwwroot/mbs`, which is built from it | Mods Before Sunday is a changed version of [ModsBeforeFriday](https://github.com/Lauriethefish/ModsBeforeFriday), which is under [AGPL 3.0](mbs/LICENSE) |

It is a program of its own, shown at an address of its own.

## Under their authors' licenses

Code, pictures and fonts by others keep their licenses, such as `server/third_party`, `song-search`, `webreplays`, `naga`, `bcdec` and BeatLeader's map type icons. [THIRD_PARTY.md](THIRD_PARTY.md) and the license files in their folders list them.

## Contributions

What you contribute is under the license of the part you change.
