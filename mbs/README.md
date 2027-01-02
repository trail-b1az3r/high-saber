# Mods Before Sunday (MBS)

A changed version of [ModsBeforeFriday](https://github.com/Lauriethefish/ModsBeforeFriday) (MBF) by Lauriethefish and its contributors, shown at https://mbs.highsaber.ing. MBF's authors don't make or support it.
Like MBF, it is under the AGPL 3.0: see [LICENSE](LICENSE). It started from MBF's commit `b930612653caae6048590a0df3e2b128bdac04e3`, without its workflow, its `ya-webadb` submodule (which `build.sh` fetches) and the font Consolas.

Changed for HighSaber since December 2026:

- The list of mods also has Vivify, Replay4Vivify and HighSaber, read from their releases, a menu of nightly and dev builds of Vivify and VTR, and mods that HighSaber's admins approved when their makers asked at https://mods.mbs.highsaber.ing (`mbf-site/src/OwnMods.ts`, `/api/mbs/mods`). The rest is MBF's list, read each time from where MBF has it.
- The background has HighSaber's colour and more kinds of notes, drawn for MBS after custom notes in Vivify maps (`mbf-site/src/FallingNotes.ts`).
- The settings have an emergency switch that lets a downgrade go on when the game's files don't have the expected CRC-32. The result is then checked for damage before the installed game is replaced (`mbf-agent/src/downgrading.rs`).
- Mods are kept for each game version instead of deleted (`mbf-agent/src/kept_mods.rs`). When MBS mods another version, the old one's mods, their files and a copy of their settings go to `ModsBeforeSunday/Kept mods/<version>` on the Quest, with a `mods.txt` that lists each file with its SHA-1 (`sha1sum -c mods.txt` checks them). They come back, and are checked, when MBS mods that version again. An interrupted move goes on the next time MBS connects. Songs, scores and what mods store elsewhere in `ModData` stay where they are, for all versions.
- Before the installed game is touched, the free space is checked, and copies of the game that an interrupted attempt left behind are removed (`mbf-agent/src/space.rs`).
- A downgrade maps the game's files and the diffs instead of reading them into memory, and writes each result next to the file before it replaces it (`mbf-agent/src/mapped.rs`). Going from 1.45.3 to 1.40.8 reads a 1.5 GB OBB and a 0.8 GB diff: held in memory, that made Android end the agent on a Quest, and the downgrade stopped with no error. If the agent does stop without finishing, the page now says so instead of showing an older log line.
- Levels carried over from a newer version come back after a downgrade (`mbf-agent/src/carried.rs`). `carry-ost/carry_ost.py save` leaves OST 8 and OST 9 of a newer game in `ModsBeforeSunday/Carried` on the Quest, with the Carried Packs mod. When MBS mods 1.40.8, it puts them into SongCore's `CustomLevels/Carried packs` and installs the mod, which shows them in OST and Extras after OST 7. For other versions they leave `CustomLevels` again. See `carry-ost/README.md`.
- Firefox works with the extension [awawausb](https://github.com/ArcaneNibble/awawausb), and the page says how to get it. ADB packets are kept to 256 KiB there, because the extension can't pass on bigger ones than about 768 KiB (`mbf-site/src/FirefoxUsb.tsx`).
- The name, texts and icon.

`./build.sh` builds it and puts it in `server/HighSaber.Server/wwwroot/mbs`, which HighSaber's server shows at `mbs.` under its own name. The workflow `.github/workflows/mbs.yml` runs it on GitHub for each push that changes `mbs/`, and commits what changed in that folder. The agent's tests: `cargo test --manifest-path mbf-agent/Cargo.toml`.

What follows is MBF's own description.

---

# This page is the ModsBeforeFriday source code
# [CLICK HERE FOR THE MODDING APP](https://lauriethefish.github.io/ModsBeforeFriday/)

[ModsBeforeFriday](https://lauriethefish.github.io/ModsBeforeFriday/) is a modding tool for Beat Saber on Quest that works entirely within the browser, using WebUSB to interact with the quest. The aim is to make installing mods as easy as possible, with no need to download special tools or hunt around for core mods.

## Query Parameters
MBF has some query parameters which can be passed with the URL. These are useful for mod developers when testing core mods before they are officially released.
- `?dev=true`: This will override the normal version check, and always prompt the user to patch the currently installed Beat Saber game. NOTE: If you are not a mod developer, this **will not help you.** All it does is allows the modloader to be installed, it does not magically make the new version support mods and using this will only prevent you from downgrading Beat Saber. This is not "get mods only".
- `?setcores=prompt`: This will prompt the user to enter an alternative core mods URL to use to test that the core mod JSON is ready for release. This URL will then be stored in the query parameter for future page refreshes.

## Project Structure

- `./mbf-agent` contains the agent, which is an executable written in Rust that is executed by the frontend via ADB. This agent does pretty much all the work, including installing mods and patching the game.
- `./mbf-agent-wrapper` is a Python script that can be used to invoke the MBF backend with a command-line-interface, handy for developers or Chromium-haters.
- `./mbf-adb-killer` is a development utility that kills any running ADB server when the frontend tries to connect to your Quest, thus avoiding conflicts between MBF and other apps *during development only.*. 
- `./mbf-res-man` contains the MBF resource management project, which contains code used by MBF to access external resources e.g. core mods, but also for updating its own resource repositories, e.g. [MBF Diffs](https://github.com/Lauriethefish/mbf-diffs/releases) whenever a new version of Beat Saber is released.
- `./mbf-zip` is a simple library for reading/writing ZIP files (and signing APKs) used by the `mbf-agent`.
- `./mbf-site` contains the frontend, which communicates with the agent via JSON. (Written in typescript with React).

## Compilation Instructions
### Build Requirements
- [yarn 1.22](https://classic.yarnpkg.com/lang/en/docs/install/)
- Rust 1.77 or newer, install with [rustup](https://rustup.rs/).
- [Android NDK](https://developer.android.com/ndk/downloads), r23b or newer.

### Setting up Rust
Install the aarch64-linux-android target:

```$ rustup target add aarch64-linux-android```

#### Environment Variables
- Set `ANDROID_NDK_HOME` to the folder containing your Android NDK.
- Set `CC_aarch64-linux-android` to `$NDK_PATH/toolchains/llvm/prebuilt/windows-x86_64/bin/aarch64-linux-android31-clang.cmd` where `$NDK_PATH` is your Android NDK root path.
- Set `AR_aarch64-linux-android` to `$NDK_PATH/toolchains/llvm/prebuilt/windows-x86_64/bin/llvm-ar.exe`.

(if on another OS, the paths may be slightly different. Please update the paths as necessary!)
#### Cargo config
Create a new file with path `~/.cargo/config.toml`. Add the following contents, replacing the `<contents of...>` with the relevant environment variable.
```toml
[target.aarch64-linux-android]
linker = "<contents OF CC_aarch64-linux-android environment variable>"
ar = "<contents OF AR_aarch64-linux-android environment variable>"
```

### Compiling Agent
- To compile the agent and copy it to the `public` directory so that it can be used by the site, run `./build_agent.ps1`.

### Debugging site
To serve the site for testing, navigate to `./mbf-site` and run `yarn start`.
(you may need to `yarn install` first).