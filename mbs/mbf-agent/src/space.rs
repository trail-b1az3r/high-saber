//! MBS: makes sure that the headset has room for modding before the installed game is touched.
//! Patching first copies the game, and removes the installed one only then: without room the player would be left without a game.

use std::{ffi::CString, fs, path::Path};

use anyhow::{anyhow, Context, Result};
use log::{info, warn};
use serde::Serialize;

use crate::parameters::PARAMETERS;

const GB: f64 = 1e9;
/// Android refuses to install apps when it is nearly full, and the modloader and such need some room too.
const SPARE: u64 = 1_000_000_000;
/// The downloads that turn the game into an older version.
const DIFFS: u64 = 500_000_000;

#[derive(Serialize)]
pub struct Space {
    /// In bytes, as everything here
    pub free: u64,
    /// What changing the version of the installed game takes, until it is done. None without a game.
    pub needed: Option<u64>,
}

pub fn get(apk_path: Option<&str>) -> Result<Space> {
    Ok(Space { free: free()?, needed: apk_path.map(|apk| needed(Path::new(apk), Path::new(&PARAMETERS.obb_dir), true)).transpose()? })
}

/// An error if there is too little room to patch the game.
pub fn check(apk_path: &str, downgrading: bool) -> Result<()> {
    enough(free()?, needed(Path::new(apk_path), Path::new(&PARAMETERS.obb_dir), downgrading)?)
}

fn enough(free: u64, needed: u64) -> Result<()> {
    info!("{:.1} GB are free, and modding needs {:.1} GB", free as f64 / GB, needed as f64 / GB);
    if free >= needed {
        return Ok(());
    }
    // Rounded up, so that following it is always enough
    let missing = ((needed - free) as f64 / GB * 10.0).ceil() / 10.0;
    Err(anyhow!("Your Quest is too full: modding needs about {:.1} GB of free space for a moment, and it has {:.1} GB. \
        Free up {missing:.1} GB more and try again. Nothing was changed: the installed game and your mods are still there", needed as f64 / GB, free as f64 / GB))
}

/// Patching has a copy of the APK and of the OBBs, and a downgrade has the old and the new one of an OBB at the same time.
fn needed(apk: &Path, obb_dir: &Path, downgrading: bool) -> Result<u64> {
    let apk = fs::metadata(apk).context("Reading the size of the game")?.len();
    let (mut obbs, mut largest) = (0, 0);
    if obb_dir.is_dir() {
        for entry in fs::read_dir(obb_dir)? {
            let about = entry?.metadata()?;
            if about.is_file() {
                obbs += about.len();
                largest = largest.max(about.len());
            }
        }
    }
    Ok(apk + obbs + SPARE + if downgrading { largest + DIFFS } else { 0 })
}

fn free() -> Result<u64> {
    let path = CString::new("/data/local/tmp")?;
    let mut about = std::mem::MaybeUninit::<libc::statvfs>::uninit();
    // SAFETY: the path ends with a zero, and `about` is only read after the call filled it
    let about = unsafe {
        if libc::statvfs(path.as_ptr(), about.as_mut_ptr()) != 0 {
            return Err(std::io::Error::last_os_error()).context("Asking for the free space");
        }
        about.assume_init()
    };
    Ok(about.f_bavail as u64 * about.f_frsize as u64)
}

/// Removes the copies of the game that an interrupted attempt left behind, which are as big as the game and which nobody sees.
/// An attempt can go on without the browser, so nothing is removed while another agent is running.
pub fn remove_old_copies() {
    let temp = Path::new(&PARAMETERS.temp);
    if !temp.exists() {
        return;
    }
    if other_agent_runs() {
        warn!("Not removing {temp:?}, as another MBS or MBF is running");
        return;
    }
    match fs::remove_dir_all(temp) {
        Ok(_) => info!("Removed the temporary files of an earlier try that did not finish"),
        Err(err) => warn!("Failed to remove {temp:?}: {err}"),
    }
}

fn other_agent_runs() -> bool {
    let own = std::process::id().to_string();
    fs::read_dir("/proc").into_iter().flatten().flatten().any(|process| {
        let id = process.file_name();
        id.to_string_lossy().bytes().all(|c| c.is_ascii_digit())
            && id.to_string_lossy() != own
            && fs::read(process.path().join("cmdline")).is_ok_and(|line| {
                line.split(|&c| c == 0).next().is_some_and(|program| program.ends_with(b"mbf-agent"))
            })
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn room_for_copies_is_asked_for() {
        let folder = std::env::temp_dir().join(format!("mbs-space-{}", std::process::id()));
        fs::create_dir_all(folder.join("obb")).unwrap();
        for (name, size) in [("game.apk", 100), ("obb/main.obb", 2000), ("obb/patch.obb", 300), ("obb/dlc", 50)] {
            fs::write(folder.join(name), vec![0; size]).unwrap();
        }
        let (apk, obbs) = (folder.join("game.apk"), folder.join("obb"));
        assert_eq!(needed(&apk, &obbs, false).unwrap(), 2450 + SPARE);
        assert_eq!(needed(&apk, &obbs, true).unwrap(), 4450 + SPARE + DIFFS);
        assert_eq!(needed(&apk, &folder.join("none"), false).unwrap(), 100 + SPARE);
        fs::remove_dir_all(folder).unwrap();
    }

    #[test]
    fn a_full_headset_is_refused_with_the_missing_amount() {
        enough(5_000_000_000, 5_000_000_000).unwrap();
        let error = enough(3_150_000_000, 5_000_000_000).unwrap_err().to_string();
        assert!(error.contains("about 5.0 GB") && error.contains("Free up 1.9 GB more"), "{error}");
    }

    #[test]
    fn the_free_space_can_be_read() {
        if Path::new("/data/local/tmp").exists() {
            assert!(free().unwrap() > 0);
        }
    }
}
