use std::collections::HashMap;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::path::{Path, PathBuf};
use std::time::SystemTime;

/// The bytes of a game that are there, without those in folders of this name. Every file is asked by itself, because what
/// its folder says about one that is still being written is out of date.
pub fn measure(folder: &Path, without: &str) -> u64 {
    let Ok(entries) = std::fs::read_dir(folder) else { return 0 };
    let sizes = entries.flatten().map(|entry| match entry.file_type() {
        Ok(kind) if kind.is_dir() => if entry.file_name() == without { 0 } else { measure(&entry.path(), without) },
        Ok(kind) if kind.is_file() => std::fs::metadata(entry.path()).map_or(0, |file| file.len()),
        _ => 0,
    });
    sizes.sum()
}

/// What was last seen of every file. Launchers write some of them again and again without a change.
#[derive(Default)]
pub struct Contents(HashMap<PathBuf, (Option<SystemTime>, u64, u64)>);

impl Contents {
    /// Returns whether one of the files has a new content, and whether all could be read. One that could not keeps what was seen.
    pub fn look(&mut self, files: &[PathBuf]) -> (bool, bool) {
        let (mut changed, mut whole) = (false, true);
        for file in files {
            let Ok(about) = std::fs::metadata(file) else { continue };
            let (time, size) = (about.modified().ok(), about.len());
            let before = self.0.get(file).copied();
            if before.is_some_and(|before| (before.0, before.1) == (time, size)) {
                continue;
            }
            let Ok(content) = std::fs::read(file) else {
                whole = false;
                continue;
            };
            let mut hasher = DefaultHasher::new();
            content.hash(&mut hasher);
            let now = hasher.finish();
            changed |= before.is_none_or(|before| before.2 != now);
            self.0.insert(file.clone(), (time, size, now));
        }
        (changed, whole)
    }
}
