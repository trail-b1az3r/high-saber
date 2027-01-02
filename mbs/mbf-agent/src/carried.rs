//! MBS: levels carried over from a newer version of the game, such as OST 8 and OST 9 for 1.40.8.
//!
//! `carry-ost/carry_ost.py save` leaves them on the Quest, while it still has the newer version, in
//! `/sdcard/ModsBeforeSunday/Carried/<name>`: a `carried.json` with the versions they are for, the SongCore levels in
//! `Levels/<pack>/<level>` with `Levels/packs.json`, and the mods that show them in `Mods/*.qmod`.
//!
//! When MBS mods a version they are for, the levels go to SongCore's `CustomLevels/Carried packs` and the mods are installed.
//! When it mods any other version, they leave `CustomLevels` again, as that version has the packs of its own or can't show them.
//! The copy in `ModsBeforeSunday/Carried` stays for the next time.

use std::{
    fs,
    path::{Path, PathBuf},
};

use anyhow::{Context, Result};
use log::{info, warn};
use serde::Deserialize;

use crate::{mod_man::ModManager, parameters::PARAMETERS};

const CARRIED: &str = "/sdcard/ModsBeforeSunday/Carried";
/// In SongCore's folder, which it loads levels from and everything under.
const FOLDER: &str = "Carried packs";

#[derive(Deserialize)]
struct Description {
    name: String,
    /// The versions, such as `1.40.8_7379`, that the levels go onto
    #[serde(rename = "for")]
    for_versions: Vec<String>,
}

#[derive(Deserialize)]
struct PackList {
    packs: Vec<PackEntry>,
}

#[derive(Deserialize)]
struct PackEntry {
    folder: String,
}

/// Puts the carried levels on, or takes them off, for the version the game now has. Returns the names of what was put on.
pub fn apply(version: &str, mod_manager: &mut ModManager) -> Result<Vec<String>> {
    apply_at(Path::new(CARRIED), &Path::new(&PARAMETERS.custom_levels).join(FOLDER), version, mod_manager)
}

fn apply_at(carried: &Path, levels_to: &Path, version: &str, mod_manager: &mut ModManager) -> Result<Vec<String>> {
    let mut put_on = Vec::new();
    if !carried.is_dir() {
        return Ok(put_on);
    }
    for entry in fs::read_dir(carried)? {
        let folder = entry?.path();
        let description = match read_description(&folder) {
            Ok(Some(description)) => description,
            Ok(None) => continue,
            Err(err) => {
                warn!("{folder:?} can't be read: {err:?}");
                continue;
            }
        };
        let packs = pack_folders(&folder.join("Levels"))?;
        if description.for_versions.iter().any(|v| v == version) {
            info!("Putting on {}, carried over for {version}", description.name);
            put_levels_on(&folder.join("Levels"), levels_to, &packs)?;
            install_mods(&folder.join("Mods"), mod_manager);
            put_on.push(description.name);
        } else {
            take_levels_off(levels_to, &packs)?;
        }
    }
    Ok(put_on)
}

fn read_description(folder: &Path) -> Result<Option<Description>> {
    let path = folder.join("carried.json");
    if !path.is_file() {
        return Ok(None);
    }
    Ok(Some(serde_json::from_str(&fs::read_to_string(&path)?).context("Parsing carried.json")?))
}

/// The pack folders that `packs.json` names. A name that would reach outside its folder is left out.
fn pack_folders(levels: &Path) -> Result<Vec<String>> {
    let list: PackList = serde_json::from_str(&fs::read_to_string(levels.join("packs.json")).context("Reading packs.json")?)
        .context("Parsing packs.json")?;
    Ok(list
        .packs
        .into_iter()
        .map(|pack| pack.folder)
        .filter(|folder| !folder.is_empty() && !folder.contains('/') && folder != "." && folder != "..")
        .collect())
}

fn put_levels_on(from: &Path, to: &Path, packs: &[String]) -> Result<()> {
    fs::create_dir_all(to)?;
    for pack in packs {
        let target = to.join(pack);
        // Written next to the old one and swapped in, so a cable that comes out leaves one or the other whole
        let writing = to.join(format!(".{pack}.writing"));
        if writing.exists() {
            fs::remove_dir_all(&writing)?;
        }
        copy_dir(&from.join(pack), &writing).with_context(|| format!("Copying {pack}"))?;
        if target.exists() {
            fs::remove_dir_all(&target)?;
        }
        fs::rename(&writing, &target)?;
    }
    fs::copy(from.join("packs.json"), to.join("packs.json")).context("Copying packs.json")?;
    Ok(())
}

fn take_levels_off(from: &Path, packs: &[String]) -> Result<()> {
    let mut took = false;
    for pack in packs {
        let folder = from.join(pack);
        if folder.exists() {
            fs::remove_dir_all(&folder)?;
            took = true;
        }
    }
    if took {
        info!("Took the carried levels out of CustomLevels, as this version isn't one they are for");
        let _ = fs::remove_file(from.join("packs.json"));
        let _ = fs::remove_dir(from); // only if nothing else is in it
    }
    Ok(())
}

fn install_mods(mods: &Path, mod_manager: &mut ModManager) {
    let Ok(entries) = fs::read_dir(mods) else { return };
    let mut qmods: Vec<PathBuf> = entries
        .filter_map(|entry| entry.ok().map(|entry| entry.path()))
        .filter(|path| path.extension().is_some_and(|ext| ext.eq_ignore_ascii_case("qmod")))
        .collect();
    qmods.sort();
    for qmod in qmods {
        let result = fs::File::open(&qmod)
            .context("Opening the mod")
            .and_then(|file| mod_manager.try_load_new_mod(file))
            .and_then(|id| mod_manager.install_mod(&id).map(|_| id));
        match result {
            Ok(id) => info!("Installed {id} for the carried levels"),
            Err(err) => warn!("{qmod:?} could not be installed: {err:?}"),
        }
    }
}

fn copy_dir(from: &Path, to: &Path) -> Result<()> {
    fs::create_dir_all(to)?;
    for entry in fs::read_dir(from)? {
        let entry = entry?;
        let target = to.join(entry.file_name());
        if entry.file_type()?.is_dir() {
            copy_dir(&entry.path(), &target)?;
        } else {
            fs::copy(entry.path(), &target)?;
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    struct Folder(PathBuf);

    impl Folder {
        fn new(name: &str) -> Self {
            let path = std::env::temp_dir().join(format!("mbs-carried-{name}-{}", std::process::id()));
            let _ = fs::remove_dir_all(&path);
            fs::create_dir_all(&path).unwrap();
            Self(path)
        }

        fn write(&self, file: &str, text: &str) {
            let path = self.0.join(file);
            fs::create_dir_all(path.parent().unwrap()).unwrap();
            fs::write(path, text).unwrap();
        }
    }

    impl Drop for Folder {
        fn drop(&mut self) {
            let _ = fs::remove_dir_all(&self.0);
        }
    }

    fn staged(quest: &Folder) {
        quest.write("Carried/OST 8 and 9/carried.json", r#"{"name": "OST 8 and OST 9", "for": ["1.40.8_7379"], "from": "1.47.0_38915"}"#);
        quest.write("Carried/OST 8 and 9/Levels/packs.json", r#"{"version": 1, "packs": [{"folder": "OST 8"}, {"folder": "OST 9"}, {"folder": "../escape"}]}"#);
        quest.write("Carried/OST 8 and 9/Levels/OST 8/01 Badly/Info.dat", "badly");
        quest.write("Carried/OST 8 and 9/Levels/OST 9/01 Flameblade/Info.dat", "flameblade");
    }

    fn levels(quest: &Folder) -> PathBuf {
        quest.0.join("CustomLevels").join(FOLDER)
    }

    #[test]
    fn levels_go_on_for_their_version_and_off_for_others() {
        let quest = Folder::new("on-off");
        staged(&quest);
        let carried = quest.0.join("Carried");
        let to = levels(&quest);

        let packs = pack_folders(&carried.join("OST 8 and 9/Levels")).unwrap();
        assert_eq!(packs, ["OST 8", "OST 9"], "a folder outside is left out");

        put_levels_on(&carried.join("OST 8 and 9/Levels"), &to, &packs).unwrap();
        assert_eq!(fs::read_to_string(to.join("OST 8/01 Badly/Info.dat")).unwrap(), "badly");
        assert_eq!(fs::read_to_string(to.join("OST 9/01 Flameblade/Info.dat")).unwrap(), "flameblade");
        assert!(to.join("packs.json").exists());

        // Again, over the last time: the same, with nothing left from writing
        put_levels_on(&carried.join("OST 8 and 9/Levels"), &to, &packs).unwrap();
        assert!(!to.join(".OST 8.writing").exists());

        take_levels_off(&to, &packs).unwrap();
        assert!(!to.exists(), "nothing else was in it");
        assert!(carried.join("OST 8 and 9/Levels/OST 8/01 Badly/Info.dat").exists(), "the staged copy stays");
    }

    #[test]
    fn a_folder_without_a_description_is_left_alone() {
        let quest = Folder::new("alone");
        quest.write("Carried/notes/readme.txt", "hi");
        assert!(read_description(&quest.0.join("Carried/notes")).unwrap().is_none());
    }
}
