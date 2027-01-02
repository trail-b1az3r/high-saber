//! MBS: files that are read through memory mapping instead of being copied into memory.
//!
//! A downgrade reads an OBB and its diff whole: 1.45.3 to 1.40.8 is a 1.5 GB OBB and a 0.8 GB diff. Copied into memory, that is
//! 2.2 GB that Android can only get back by killing the agent, which it does on a Quest with apps open: the downgrade then stops
//! with no error at all. Mapped pages are the file's own, so Android drops and rereads them instead.

use std::{fs::File, ops::Deref, os::fd::AsRawFd, path::Path};

use anyhow::{Context, Result};

pub struct Mapped {
    address: *mut libc::c_void,
    len: usize,
}

impl Mapped {
    pub fn open(path: &Path) -> Result<Self> {
        let file = File::open(path).with_context(|| format!("Opening {path:?}"))?;
        let len = file.metadata()?.len() as usize;
        if len == 0 {
            return Ok(Self { address: std::ptr::null_mut(), len });
        }
        // SAFETY: a fresh, read-only, private mapping of a file that is open. The mapping stays valid after the file is closed.
        let address = unsafe { libc::mmap(std::ptr::null_mut(), len, libc::PROT_READ, libc::MAP_PRIVATE, file.as_raw_fd(), 0) };
        if address == libc::MAP_FAILED {
            return Err(std::io::Error::last_os_error()).with_context(|| format!("Mapping {path:?}"));
        }
        // Only a hint: the patch reads the file mostly from start to end
        // SAFETY: the range is the mapping that was just made
        unsafe { libc::madvise(address, len, libc::MADV_SEQUENTIAL) };
        Ok(Self { address, len })
    }
}

impl Deref for Mapped {
    type Target = [u8];

    fn deref(&self) -> &[u8] {
        if self.len == 0 {
            return &[];
        }
        // SAFETY: the mapping is `len` bytes long, readable and lives as long as `self`. Nothing in the agent writes the file
        // while it is mapped: results are written to another file first.
        unsafe { std::slice::from_raw_parts(self.address as *const u8, self.len) }
    }
}

impl Drop for Mapped {
    fn drop(&mut self) {
        if self.len > 0 {
            // SAFETY: the mapping was made in `open` and is not used after this
            unsafe { libc::munmap(self.address, self.len) };
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_mapped_file_reads_as_its_contents() {
        let folder = std::env::temp_dir().join(format!("mbs-mapped-{}", std::process::id()));
        std::fs::create_dir_all(&folder).unwrap();
        let contents: Vec<u8> = (0..100_000u32).map(|i| (i % 251) as u8).collect();
        std::fs::write(folder.join("full"), &contents).unwrap();
        std::fs::write(folder.join("empty"), []).unwrap();
        assert!(*Mapped::open(&folder.join("full")).unwrap() == contents[..]);
        assert!(Mapped::open(&folder.join("empty")).unwrap().is_empty());
        assert!(Mapped::open(&folder.join("none")).is_err());
        std::fs::remove_dir_all(folder).unwrap();
    }
}
