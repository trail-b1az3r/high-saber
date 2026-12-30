# Better Song Search for HighSaber

A fork of [BetterSongSearch for Quest](https://github.com/bsq-ports/BetterSongSearchQuest) 2.2.13 (commit `6eb3674`), for Beat Saber 1.47.0, 1.40.8 and 1.40.6. It replaces the original: both have the same mod id. MIT, see [LICENSE](LICENSE).

What this fork adds:

- **Ranked Status > HighSaber Ranked** only shows maps your HighSaber server has ranked. The stars, the star filter and sorting by stars then use HighSaber's own stars. The list comes from the server the HighSaber mod is linked to, and is kept on the headset for when that is offline.
- **Song artist(s)**, first in the BeatSaver box. Part of a name is enough. Commas separate several artists, and `!` in front hides them instead.
- **Request rank** under a selected song asks for it to be ranked on HighSaber. The HighSaber mod has to be linked. Light shows have no such button.
- **By Artist**, next to **By Uploader** under a selected song.

`bash build.sh` makes `BetterSongSearch.qmod`, `bash ../scripts/for-1.40.6.sh song-search` the one for 1.40.6, `bash for-1.47.0.sh` the one for 1.47.0, `bash test/run.sh` tests the text rules of the artist filter.

The one for 1.47.0 comes from the original's own 2.3.4 for that game (commit `d9cc010`), with these changes on it as `1.47.0.patch`. A change here goes into that patch too.

The rest is the original's README.

---

# Better Song Search

Searching, downloading and playing songs, now with 100% less annoying!

*This mod is a port of PC version of [BetterSongSearch](https://github.com/kinsi55/BeatSaber_BetterSongSearch) for Quest.*

## Features

- Wide variety of filtering / searching and sorting options
- Absolute banger of a UI that gives you as much information as possible at a single glance
- Preview of Songs that you havent downloaded yet 😮
- Uses a locally cached database (Via SongDetailsCache) so all inputs are reflected instantly-ish at the cost of being unable to find songs which have been uploaded in the last couple of hours
- Accessible while in a Multiplayer lobby!
- Button to pick random songs based off your filter settings if you're trying to discover new stuff
- Download queue / history which is kept until the game is closed
- Songs can directly be played from the search, no need to manually look for them after downloading
- If downloads fail for some reason they are retried


## Credits

* [FrozenAlex](https://github.com/FrozenAlex) - rewrote most of the project
* [Christoffyw](https://github.com/Christoffyw) - implemented multiple features
* [RedBrumbler](https://github.com/RedBrumbler) - BSML and SongDetails ports
* [Mello](https://www.pixiv.net/en/users/27903714) - author of the art used for the cover
* [Futuremappermydud](https://github.com/Futuremappermydud) - implemented filtering and sorting logic and some UI
* [FernTheDev](https://github.com/Fernthedev) - huge help with UI before the rewrite
* [zoller27osu](https://github.com/zoller27osu), [Sc2ad](https://github.com/Sc2ad) and [jakibaki](https://github.com/jakibaki) - [beatsaber-hook](https://github.com/sc2ad/beatsaber-hook)
* [raftario](https://github.com/raftario) 
* [Lauriethefish](https://github.com/Lauriethefish) and [danrouse](https://github.com/danrouse) for [this template](https://github.com/Lauriethefish/quest-mod-template)
* [kinsi55](https://github.com/kinsi55) - original mod author
