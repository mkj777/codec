use std::collections::HashMap;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::path::PathBuf;
use std::time::SystemTime;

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
