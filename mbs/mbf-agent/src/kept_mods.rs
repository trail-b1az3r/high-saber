//! MBS: keeps the mods of each game version, so that they come back when that version is installed again.
//!
//! Mods only work on the version they were made for, and a newly modded version must start without the old ones. Instead of deleting
//! them, this moves them to `/sdcard/ModsBeforeSunday/Kept mods/<version>`, laid out as they were on the Quest, with a `mods.txt`
//! that lists the mods, and every file with its SHA-1 in the format of `sha1sum`.
//!
//! Every move can be stopped at any point, for example by a cable: a folder carries a suffix while its files are on the way, and its
//! `mods.txt` is written first, so [Keeper::finish_interrupted] can go on from there.

use std::{
    collections::BTreeSet,
    fs,
    io::Read,
    path::{Component, Path, PathBuf},
    process::Command,
};

use anyhow::{anyhow, Context, Result};
use log::{info, warn};
use serde::{Deserialize, Serialize};
use sha1::{Digest, Sha1};

use crate::parameters::PARAMETERS;

const LIST: &str = "mods.txt";
/// Where older builds of MBF had their QMODs. They would be installed on the next version if they stayed.
const OLD_QMODS: &str = "ModsBeforeFriday/Mods/";
/// What a folder's name ends with while its files are being moved into it...
const KEEPING: &str = ".keeping";
/// ...and while they are being moved back.
const RESTORING: &str = ".restoring";
/// In a folder of mods that were kept for a version before the current ones. A number follows.
const OLDER: &str = " (older ";
/// In a folder with what was not as it should be when the mods were moved back. A number follows.
const DAMAGED: &str = " (damaged ";
/// For files that belong to no known mod.
const UNKNOWN: &str = "unknown version";

/// The parts of a `mod.json` that say where its files go. Read loosely: mods of any age are kept.
#[derive(Deserialize, Default)]
#[serde(rename_all = "camelCase", default)]
struct Manifest {
    id: String,
    name: String,
    version: String,
    mod_files: Vec<String>,
    late_mod_files: Vec<String>,
    library_files: Vec<String>,
    file_copies: Vec<FileCopy>,
}

#[derive(Deserialize)]
struct FileCopy {
    destination: String,
}

/// A mod in the folder of packages.
struct Package {
    folder: PathBuf,
    manifest: Manifest,
}

/// The mods that are there for a game version.
#[derive(Serialize, Debug, PartialEq)]
pub struct KeptMods {
    pub version: String,
    pub mods: usize,
    /// Where they are on the Quest.
    pub folder: String,
    /// True if they are still where MBF left them, and only move the next time the game's version is changed.
    pub left_over: bool,
}

/// What happened when mods were moved back.
#[derive(Serialize, Debug, Default)]
pub struct RestoredMods {
    pub version: String,
    /// How many files are back and have the right SHA-1.
    pub files: usize,
    /// Files with another SHA-1 than when they were kept, or that are gone.
    pub damaged: Vec<String>,
    /// Mods that could not be made to work again.
    pub failed_mods: Vec<String>,
    /// The IDs of the mods that were on.
    #[serde(skip_serializing)]
    pub were_on: Vec<String>,
}

/// What a `mods.txt` says.
#[derive(Default)]
struct List {
    /// The ID of each mod, and whether it was on.
    mods: Vec<(String, bool)>,
    /// SHA-1 and path below the storage of each file.
    files: Vec<(String, String)>,
}

pub struct Keeper {
    /// The Quest's storage, `/sdcard`. All paths in lists are below it.
    storage: PathBuf,
    /// The game's folder in `ModData`, below the storage.
    data: String,
    kept: PathBuf,
}

impl Keeper {
    pub fn new() -> Self {
        Self::at(Path::new("/sdcard"), &PARAMETERS.apk_id)
    }

    fn at(storage: &Path, apk_id: &str) -> Self {
        let kept = storage.join("ModsBeforeSunday/Kept mods");
        Self {
            storage: storage.to_owned(),
            data: format!("ModData/{apk_id}"),
            // Other games than Beat Saber don't mix with it
            kept: if apk_id == "com.beatgames.beatsaber" { kept } else { kept.join(apk_id) },
        }
    }

    fn packages_dir(&self) -> PathBuf {
        self.storage.join(&self.data).join("Packages")
    }

    /// The folders that the modloader loads from.
    fn loaded_dirs(&self) -> [PathBuf; 3] {
        ["early_mods", "mods", "libs"].map(|name| self.storage.join(&self.data).join("Modloader").join(name))
    }

    /// Settings and files that mods put elsewhere stay in place for the next version too: of these, a copy is kept.
    fn is_copied(&self, file: &str) -> bool {
        !["Modloader", "Packages"].iter().any(|dir| file.starts_with(&format!("{}/{dir}/", self.data))) && !file.starts_with(OLD_QMODS)
    }

    /// The versions that have mods waiting: the kept ones, and those whose packages MBF left behind. `modded_version` is the
    /// version whose mods are in use, if any.
    pub fn all(&self, modded_version: Option<&str>) -> Result<Vec<KeptMods>> {
        let mut all = Vec::new();
        for (version, folder) in folders_in(&self.kept)? {
            if version == UNKNOWN || [KEEPING, RESTORING, OLDER, DAMAGED].iter().any(|mark| version.contains(mark)) || !folder.join(LIST).is_file() {
                continue;
            }
            let mods = read_list(&folder)?.mods.len();
            all.push(KeptMods { version, mods, folder: folder.to_string_lossy().into_owned(), left_over: false });
        }
        for (version, folder) in folders_in(&self.packages_dir())? {
            let mods = packages_in(&folder)?.len();
            if mods > 0 && Some(version.as_str()) != modded_version && !all.iter().any(|kept| kept.version == version) {
                all.push(KeptMods { version, mods, folder: folder.to_string_lossy().into_owned(), left_over: true });
            }
        }
        all.retain(|kept| kept.mods > 0);
        Ok(all)
    }

    /// Moves all mods out of the way, to the folder of their version. Returns what was kept of the version that was in use.
    pub fn keep_all(&self) -> Result<Option<KeptMods>> {
        self.finish_interrupted()?;
        let versions: Vec<(String, Vec<Package>)> = folders_in(&self.packages_dir())?
            .into_iter()
            .map(|(version, folder)| Ok((version, packages_in(&folder)?)))
            .filter(|found| !matches!(found, Ok((_, packages)) if packages.is_empty()))
            .collect::<Result<_>>()?;
        let used = self.version_in_use(&versions)?;
        let mut result = None;
        for (version, packages) in &versions {
            let in_use = used.as_ref() == Some(version);
            let kept = self.keep(version, packages, in_use)?;
            if in_use {
                result = kept;
            }
        }
        // Files that no mod here put there, such as from another tool
        if used.is_none() {
            self.keep(UNKNOWN, &[], true)?;
        }
        Ok(result)
    }

    /// The version whose files the modloader has. Packages of several versions can be there, and files of the same name in
    /// several of them, so the contents decide.
    fn version_in_use(&self, versions: &[(String, Vec<Package>)]) -> Result<Option<String>> {
        // With all mods off there is nothing to compare, but one version leaves no doubt
        if let [(version, _)] = versions {
            return Ok(Some(version.clone()));
        }
        let mut best: Option<(usize, std::time::SystemTime, &String)> = None;
        for (version, packages) in versions {
            let mut same = 0;
            for package in packages {
                for (from, to) in self.loaded_files(package) {
                    if same_contents(&from, &to)? {
                        same += 1;
                    }
                }
            }
            let changed = fs::metadata(self.packages_dir().join(version))?.modified()?;
            if same > 0 && best.map_or(true, |(most, when, _)| (same, changed) > (most, when)) {
                best = Some((same, changed, version));
            }
        }
        Ok(best.map(|(_, _, version)| version.clone()))
    }

    /// Each file of a package that the modloader loads: in the package, and where the modloader has it.
    fn loaded_files(&self, package: &Package) -> Vec<(PathBuf, PathBuf)> {
        let Manifest { mod_files, late_mod_files, library_files, .. } = &package.manifest;
        let [early, late, libs] = self.loaded_dirs();
        [(mod_files, early), (late_mod_files, late), (library_files, libs)]
            .into_iter()
            .flat_map(|(files, dir)| {
                files.iter().filter_map(move |file| Some((package.folder.join(file), dir.join(Path::new(file).file_name()?)))).collect::<Vec<_>>()
            })
            .collect()
    }

    fn keep(&self, version: &str, packages: &[Package], in_use: bool) -> Result<Option<KeptMods>> {
        let mut files = BTreeSet::new();
        let packages_dir = self.packages_dir().join(version);
        add_files(&packages_dir, &mut files)?;
        if in_use {
            for dir in self.loaded_dirs() {
                add_files(&dir, &mut files)?;
            }
            add_files(&self.storage.join(OLD_QMODS), &mut files)?;
        }
        if files.is_empty() {
            return Ok(None);
        }

        let mut text = format!(
            "# The mods of Beat Saber {version}, kept by Mods Before Sunday on {}.\n\
             # They move back when Mods Before Sunday mods this version again. Each file is listed with its SHA-1:\n\
             # to check them yourself, run `sha1sum -c {LIST}` in this folder.\n#\n",
            now()
        );
        for package in packages {
            // Without a version in use, nobody knows which of its mods were on, and most people use the mods they install
            let on = !in_use || self.loaded_files(package).iter().all(|(_, to)| to.is_file());
            let one_line = |text: &str| text.replace(['\n', '\r'], " ");
            let Manifest { id, version, name, file_copies, .. } = &package.manifest;
            text += &format!("# mod {} {} {} {}\n", one_line(id), one_line(version), if on { "on" } else { "off" }, one_line(name));
            if in_use && on {
                let copies = file_copies.iter().map(|copy| self.storage.join(copy.destination.trim_start_matches("/sdcard/")));
                files.extend(copies.filter(|file| file.starts_with(self.storage.join(&self.data)) && file.is_file()));
            }
        }
        if in_use {
            add_files(&self.storage.join(&self.data).join("Configs"), &mut files)?;
        }

        info!("Keeping the {} mods of version {version} ({} files)", packages.len(), files.len());
        for file in &files {
            let name = file.strip_prefix(&self.storage)?.to_str().ok_or(anyhow!("The name of {file:?} is not UTF-8"))?;
            text += &format!("{}  {name}\n", sha1_of(file)?);
        }

        let (folder, moving) = (self.kept.join(version), self.kept.join(format!("{version}{KEEPING}")));
        fs::create_dir_all(&moving).with_context(|| format!("Creating {moving:?}"))?;
        // Under its own name only when it is whole
        fs::write(moving.join("list"), text)?;
        fs::rename(moving.join("list"), moving.join(LIST))?;
        self.finish_keeping(&moving, &folder)?;
        Ok(Some(KeptMods { version: version.to_owned(), mods: packages.len(), folder: folder.to_string_lossy().into_owned(), left_over: false }))
    }

    fn finish_keeping(&self, moving: &Path, folder: &Path) -> Result<()> {
        for (sha1, file) in &read_list(moving)?.files {
            let (from, to) = (self.storage.join(file), moving.join(file));
            if !from.is_file() {
                continue; // It was moved before this was interrupted
            }
            if self.is_copied(file) {
                // The copy may have been cut off
                if !to.is_file() || sha1_of(&to)? != *sha1 {
                    copy(&from, &to)?;
                }
            } else {
                move_file(&from, &to)?;
            }
        }
        if folder.exists() {
            set_aside(folder, folder, OLDER)?;
        }
        fs::rename(moving, folder)?;
        self.remove_empty_packages();
        Ok(())
    }

    /// Moves the kept mods of a version back. `None` if there are none.
    /// The folders that mods are loaded from must be empty, as they are after [Keeper::keep_all].
    pub fn restore(&self, version: &str) -> Result<Option<RestoredMods>> {
        let folder = self.kept.join(version);
        if !folder.join(LIST).is_file() {
            return Ok(None);
        }
        let claimed = self.kept.join(format!("{version}{RESTORING}"));
        fs::rename(&folder, &claimed)?;
        self.finish_restoring(&claimed).map(Some)
    }

    fn finish_restoring(&self, claimed: &Path) -> Result<RestoredMods> {
        let list = read_list(claimed)?;
        let name = claimed.file_name().unwrap_or_default().to_string_lossy();
        let version = name.trim_end_matches(RESTORING).to_owned();
        info!("Moving the {} mods of version {version} back ({} files)", list.mods.len(), list.files.len());

        let mut result = RestoredMods { version, ..Default::default() };
        for (sha1, file) in &list.files {
            let (from, to) = (claimed.join(file), self.storage.join(file));
            // Moved before this was interrupted, if it isn't there any more
            let there = if from.is_file() { &from } else { &to };
            if !there.is_file() || sha1_of(there)? != *sha1 {
                warn!("{file} is not as it was kept");
                result.damaged.push(file.clone());
                // A damaged file of a mod must not be loaded; settings in use are only replaced by whole ones
                continue;
            }
            if from.is_file() {
                move_file(&from, &to)?;
            }
            result.files += 1;
        }
        result.were_on = list.mods.into_iter().filter(|(_, on)| *on).map(|(id, _)| id).collect();

        if result.damaged.is_empty() {
            fs::remove_dir_all(claimed)?;
        } else {
            set_aside(claimed, &self.kept.join(&result.version), DAMAGED)?;
        }
        Ok(result)
    }

    /// Goes on with moves that were interrupted, such as when the cable was pulled out.
    pub fn finish_interrupted(&self) -> Result<()> {
        for (name, folder) in folders_in(&self.kept)? {
            if let Some(version) = name.strip_suffix(KEEPING) {
                if folder.join(LIST).is_file() {
                    info!("Keeping the mods of version {version} was interrupted: going on");
                    self.finish_keeping(&folder, &self.kept.join(version))?;
                } else {
                    fs::remove_dir_all(&folder)?; // Nothing was moved yet
                }
            }
        }
        for (name, folder) in folders_in(&self.kept)? {
            if name.ends_with(RESTORING) {
                info!("Moving mods back was interrupted: going on");
                self.finish_restoring(&folder)?;
            }
        }
        Ok(())
    }

    fn remove_empty_packages(&self) {
        for (_, folder) in folders_in(&self.packages_dir()).unwrap_or_default() {
            remove_if_empty(&folder);
        }
    }
}

/// Each folder in `dir`, with its name. None if `dir` isn't there.
fn folders_in(dir: &Path) -> Result<Vec<(String, PathBuf)>> {
    if !dir.is_dir() {
        return Ok(Vec::new());
    }
    let mut folders = Vec::new();
    for entry in fs::read_dir(dir).with_context(|| format!("Reading {dir:?}"))? {
        let entry = entry?;
        if entry.file_type()?.is_dir() {
            folders.push((entry.file_name().to_string_lossy().into_owned(), entry.path()));
        }
    }
    folders.sort();
    Ok(folders)
}

fn packages_in(dir: &Path) -> Result<Vec<Package>> {
    Ok(folders_in(dir)?
        .into_iter()
        .filter_map(|(_, folder)| {
            let manifest: Manifest = serde_json::from_slice(&fs::read(folder.join("mod.json")).ok()?).ok()?;
            (!manifest.id.is_empty()).then_some(Package { folder, manifest })
        })
        .collect())
}

/// Adds all files below `dir`.
fn add_files(dir: &Path, files: &mut BTreeSet<PathBuf>) -> Result<()> {
    if !dir.is_dir() {
        return Ok(());
    }
    for entry in fs::read_dir(dir).with_context(|| format!("Reading {dir:?}"))? {
        let path = entry?.path();
        if path.is_dir() {
            add_files(&path, files)?;
        } else if path.is_file() {
            files.insert(path);
        }
    }
    Ok(())
}

fn read_list(folder: &Path) -> Result<List> {
    let text = fs::read_to_string(folder.join(LIST)).with_context(|| format!("Reading the list of mods in {folder:?}"))?;
    let mut list = List::default();
    for line in text.lines() {
        if let Some(about) = line.strip_prefix("# mod ") {
            let mut parts = about.split(' ');
            if let (Some(id), Some(_), Some(on)) = (parts.next(), parts.next(), parts.next()) {
                list.mods.push((id.to_owned(), on == "on"));
            }
        } else if let Some((sha1, file)) = line.split_once("  ").filter(|_| !line.starts_with('#')) {
            // People can edit the list: nothing outside of the mods' folder is touched because of it
            if (file.starts_with("ModData/") || file.starts_with(OLD_QMODS)) && Path::new(file).components().all(|part| matches!(part, Component::Normal(_))) {
                list.files.push((sha1.to_lowercase(), file.to_owned()));
            }
        }
    }
    Ok(list)
}

fn sha1_of(file: &Path) -> Result<String> {
    let mut source = fs::File::open(file).with_context(|| format!("Opening {file:?}"))?;
    let (mut hash, mut buffer) = (Sha1::new(), vec![0; 1 << 17]);
    loop {
        match source.read(&mut buffer).with_context(|| format!("Reading {file:?}"))? {
            0 => break,
            read => hash.update(&buffer[..read]),
        }
    }
    Ok(hash.finalize().iter().map(|byte| format!("{byte:02x}")).collect())
}

fn same_contents(a: &Path, b: &Path) -> Result<bool> {
    let (Ok(about_a), Ok(about_b)) = (fs::metadata(a), fs::metadata(b)) else {
        return Ok(false);
    };
    Ok(about_a.is_file() && about_b.is_file() && about_a.len() == about_b.len() && sha1_of(a)? == sha1_of(b)?)
}

fn copy(from: &Path, to: &Path) -> Result<()> {
    fs::create_dir_all(to.parent().context("A file is in a folder")?)?;
    fs::copy(from, to).with_context(|| format!("Copying {from:?} to {to:?}"))?;
    Ok(())
}

fn move_file(from: &Path, to: &Path) -> Result<()> {
    fs::create_dir_all(to.parent().context("A file is in a folder")?)?;
    fs::rename(from, to).with_context(|| format!("Moving {from:?} to {to:?}"))?;
    if let Some(folder) = from.parent() {
        remove_if_empty(folder);
    }
    Ok(())
}

/// Removes a folder that has no files in it, nor in the folders in it. Only for tidiness, so failing is fine.
fn remove_if_empty(folder: &Path) {
    for (_, inner) in folders_in(folder).unwrap_or_default() {
        remove_if_empty(&inner);
    }
    let _ = fs::remove_dir(folder);
}

/// Renames a folder to `name` with a mark and the first number that is free, so that nothing is ever overwritten.
fn set_aside(folder: &Path, name: &Path, mark: &str) -> Result<()> {
    let name = name.to_string_lossy();
    let free = (1..).map(|number| PathBuf::from(format!("{name}{mark}{number})"))).find(|path| !path.exists());
    let free = free.context("There is always a free number")?;
    fs::rename(folder, &free).with_context(|| format!("Renaming {folder:?} to {free:?}"))
}

/// The Quest's own date and time.
fn now() -> String {
    Command::new("date")
        .arg("+%Y-%m-%d %H:%M")
        .output()
        .ok()
        .and_then(|output| String::from_utf8(output.stdout).ok())
        .map(|text| text.trim().to_owned())
        .unwrap_or_default()
}

#[cfg(test)]
mod tests {
    use super::*;

    const DATA: &str = "ModData/com.beatgames.beatsaber";

    struct Quest {
        storage: PathBuf,
        keeper: Keeper,
    }

    impl Quest {
        fn new(name: &str) -> Self {
            let storage = std::env::temp_dir().join(format!("mbs-kept-{name}-{}", std::process::id()));
            let _ = fs::remove_dir_all(&storage);
            fs::create_dir_all(&storage).unwrap();
            let keeper = Keeper::at(&storage, "com.beatgames.beatsaber");
            Self { storage, keeper }
        }

        fn write(&self, file: &str, text: &str) {
            let path = self.storage.join(file);
            fs::create_dir_all(path.parent().unwrap()).unwrap();
            fs::write(path, text).unwrap();
        }

        /// A mod with one file for the modloader, and its file in the modloader's folder if it is on
        fn add_mod(&self, version: &str, id: &str, on: bool) {
            let package = format!("{DATA}/Packages/{version}/{id}_v1.0.0");
            self.write(&format!("{package}/mod.json"), &format!(
                r#"{{"id":"{id}","name":"The {id} mod","version":"1.0.0","lateModFiles":["lib{id}.so"],"fileCopies":[{{"name":"a","destination":"/sdcard/{DATA}/Mods/{id}/a.txt"}}]}}"#
            ));
            self.write(&format!("{package}/lib{id}.so"), &format!("{id} for {version}"));
            self.write(&format!("{package}/a"), &format!("text of {id}"));
            if on {
                self.write(&format!("{DATA}/Modloader/mods/lib{id}.so"), &format!("{id} for {version}"));
                self.write(&format!("{DATA}/Mods/{id}/a.txt"), &format!("text of {id}"));
            }
        }

        /// Path and contents of each file below `folder`
        fn files(&self, folder: &str) -> Vec<(String, String)> {
            let mut files = BTreeSet::new();
            add_files(&self.storage.join(folder), &mut files).unwrap();
            files.iter().map(|file| (file.strip_prefix(&self.storage).unwrap().to_str().unwrap().to_owned(), fs::read_to_string(file).unwrap())).collect()
        }

        fn kept(&self, name: &str) -> PathBuf {
            self.storage.join("ModsBeforeSunday/Kept mods").join(name)
        }
    }

    impl Drop for Quest {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.storage);
        }
    }

    fn quest_with_mods(name: &str) -> Quest {
        let quest = Quest::new(name);
        quest.add_mod("1.40.8_7379", "one", true);
        quest.add_mod("1.40.8_7379", "two", false);
        quest.write(&format!("{DATA}/Configs/one.json"), "settings for 1.40.8");
        quest.write(&format!("{DATA}/Modloader/libsl2.so"), "the modloader");
        quest.write(&format!("{DATA}/Mods/SongCore/CustomLevels/song/Info.dat"), "a song");
        quest.write("ModData/com.beatgames.beatsaber/Mods/datakeeper/PlayerData.dat", "scores");
        quest
    }

    #[test]
    fn mods_come_back_with_their_version() {
        let quest = quest_with_mods("back");
        let before = quest.files("ModData");

        let kept = quest.keeper.keep_all().unwrap().unwrap();
        assert_eq!((kept.version.as_str(), kept.mods), ("1.40.8_7379", 2));
        assert!(quest.files(&format!("{DATA}/Modloader/mods")).is_empty() && quest.files(&format!("{DATA}/Packages")).is_empty());
        assert_eq!(quest.files(&format!("{DATA}/Mods")).len(), 3, "songs, scores and what mods have elsewhere stay");
        assert_eq!(quest.files(&format!("{DATA}/Configs")).len(), 1);
        assert_eq!(quest.keeper.all(Some("1.47.0_1")).unwrap(), [kept]);

        // The list can be checked with the usual tool
        let check = Command::new("sha1sum").args(["--strict", "-c", LIST]).current_dir(quest.kept("1.40.8_7379")).output().unwrap();
        assert!(check.status.success(), "{}", String::from_utf8_lossy(&check.stderr));

        // The newer version has mods and settings of its own
        quest.add_mod("1.47.0_1", "one", true);
        quest.write(&format!("{DATA}/Configs/one.json"), "settings for 1.47.0");
        assert!(quest.keeper.restore("1.45.3_1").unwrap().is_none());

        assert_eq!(quest.keeper.keep_all().unwrap().unwrap().version, "1.47.0_1");
        let restored = quest.keeper.restore("1.40.8_7379").unwrap().unwrap();
        assert_eq!((restored.files, restored.damaged.len()), (9, 0));
        assert_eq!(restored.were_on, ["one"]);
        assert_eq!(quest.files("ModData"), before);
        assert!(!quest.kept("1.40.8_7379").exists());
        assert!(quest.kept("1.47.0_1").exists());
    }

    #[test]
    fn damaged_and_missing_files_are_found_and_not_loaded() {
        let quest = quest_with_mods("damaged");
        quest.keeper.keep_all().unwrap();
        let folder = "ModsBeforeSunday/Kept mods/1.40.8_7379";
        quest.write(&format!("{folder}/{DATA}/Modloader/mods/libone.so"), "broken");
        fs::remove_file(quest.storage.join(format!("{folder}/{DATA}/Packages/1.40.8_7379/two_v1.0.0/libtwo.so"))).unwrap();

        let restored = quest.keeper.restore("1.40.8_7379").unwrap().unwrap();
        assert_eq!(restored.damaged, [format!("{DATA}/Modloader/mods/libone.so"), format!("{DATA}/Packages/1.40.8_7379/two_v1.0.0/libtwo.so")]);
        assert!(quest.files(&format!("{DATA}/Modloader/mods")).is_empty());
        assert!(quest.kept("1.40.8_7379 (damaged 1)").join(DATA).join("Modloader/mods/libone.so").exists());
        assert!(quest.keeper.all(Some("1.40.8_7379")).unwrap().is_empty());
    }

    #[test]
    fn interrupted_moves_go_on() {
        // Stops after each number of files, in both directions
        for moved in 0..9 {
            let quest = quest_with_mods(&format!("interrupted-{moved}"));
            let before = quest.files("ModData");
            quest.keeper.keep_all().unwrap();
            let (whole, moving) = (quest.kept("1.40.8_7379"), quest.kept("1.40.8_7379.keeping"));
            let list = read_list(&whole).unwrap().files;
            fs::rename(&whole, &moving).unwrap();
            for (_, file) in &list[moved..] {
                move_file(&moving.join(file), &quest.storage.join(file)).unwrap();
            }
            quest.keeper.finish_interrupted().unwrap();
            assert!(whole.exists() && !moving.exists());

            let restoring = quest.kept("1.40.8_7379.restoring");
            fs::rename(&whole, &restoring).unwrap();
            for (_, file) in &list[..moved] {
                move_file(&restoring.join(file), &quest.storage.join(file)).unwrap();
            }
            quest.keeper.finish_interrupted().unwrap();
            assert_eq!(quest.files("ModData"), before);
            assert!(quest.files("ModsBeforeSunday").is_empty());
        }
    }

    #[test]
    fn the_version_in_use_is_found_among_several() {
        let quest = Quest::new("several");
        quest.add_mod("1.40.8_7379", "one", false); // Left behind by MBF
        quest.add_mod("1.45.3_1", "one", true);
        let waiting = quest.keeper.all(Some("1.45.3_1")).unwrap();
        assert!(waiting[0].version == "1.40.8_7379" && waiting[0].left_over);
        assert_eq!(quest.keeper.keep_all().unwrap().unwrap().version, "1.45.3_1");
        assert!(quest.keeper.all(None).unwrap().iter().all(|kept| !kept.left_over));
        assert_eq!(quest.keeper.restore("1.40.8_7379").unwrap().unwrap().were_on, ["one"]);
    }

    #[test]
    fn nothing_kept_is_overwritten() {
        let quest = Quest::new("older");
        for _ in 0..3 {
            quest.add_mod("1.40.8_7379", "one", true);
            quest.keeper.keep_all().unwrap();
        }
        assert!(quest.kept("1.40.8_7379 (older 1)").exists() && quest.kept("1.40.8_7379 (older 2)").exists());
        assert_eq!(quest.keeper.all(None).unwrap().len(), 1);
        // Files without a mod, such as from another tool
        quest.write(&format!("{DATA}/Modloader/libs/libother.so"), "other");
        assert!(quest.keeper.keep_all().unwrap().is_none());
        assert!(quest.kept(UNKNOWN).exists());
        assert!(quest.keeper.keep_all().unwrap().is_none());
    }

    #[test]
    fn an_edited_list_reaches_nothing_else() {
        let quest = quest_with_mods("edited");
        quest.keeper.keep_all().unwrap();
        let list = quest.kept("1.40.8_7379").join(LIST);
        let text = fs::read_to_string(&list).unwrap();
        for file in ["../../DCIM/a", "/data/a", "ModData/../DCIM/a", "DCIM/a"] {
            fs::write(&list, format!("{text}da39a3ee5e6b4b0d3255bfef95601890afd80709  {file}\n")).unwrap();
            assert_eq!(read_list(list.parent().unwrap()).unwrap().files.len(), 9);
        }
    }
}
