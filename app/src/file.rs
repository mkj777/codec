use std::fs::{self, File};
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::time::{Duration, SystemTime};

use windows::Win32::Storage::FileSystem::{REPLACEFILE_IGNORE_MERGE_ERRORS, ReplaceFileW};
use windows::core::HSTRING;

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Outcome {
    Loaded,
    Missing,
    Recovered,
    Unreadable,
}

impl Outcome {
    pub fn name(self) -> &'static str {
        match self {
            Self::Loaded => "loaded",
            Self::Missing => "missing",
            Self::Recovered => "recovered",
            Self::Unreadable => "unreadable",
        }
    }
}

/// A file that is replaced as a whole and keeps its previous state as a backup. An unreadable file is set aside, never overwritten.
pub struct SafeFile {
    pub path: PathBuf,
    writable: bool,
}

enum Read {
    Good(Vec<u8>),
    Missing,
    Bad,
    Locked,
}

/// Length and time of a file. Both together tell whether somebody has written it since.
pub type Stamp = Option<(u64, SystemTime)>;

pub fn stamp(path: &Path) -> Stamp {
    stamp_of(&fs::metadata(path).ok()?)
}

pub fn stamp_of(file: &fs::Metadata) -> Stamp {
    Some((file.len(), file.modified().ok()?))
}

impl SafeFile {
    pub fn new(path: PathBuf) -> Self {
        Self { path, writable: true }
    }

    fn beside(&self, ending: &str) -> PathBuf {
        let mut name = self.path.clone().into_os_string();
        name.push(ending);
        name.into()
    }

    pub fn load(&mut self, valid: impl Fn(&[u8]) -> bool) -> (Outcome, Option<Vec<u8>>) {
        let read = |path: &Path| match retry(|| found(fs::read(path))) {
            Ok(Some(content)) if valid(text(&content)) => Read::Good(content),
            Ok(Some(_)) => Read::Bad,
            Ok(None) => Read::Missing,
            Err(_) => Read::Locked,
        };
        let main = read(&self.path);
        let missing = matches!(main, Read::Missing);
        match main {
            Read::Good(content) => return (Outcome::Loaded, Some(content)),
            Read::Bad => self.writable &= set_aside(&self.path),
            Read::Missing => {}
            // Nothing says that the file is damaged, so the backup must not take its place.
            Read::Locked => {
                self.writable = false;
                return (Outcome::Unreadable, None);
            }
        }
        let backup = self.beside(".bak");
        match read(&backup) {
            Read::Good(content) => (Outcome::Recovered, Some(content)),
            Read::Missing if missing => (Outcome::Missing, None),
            Read::Missing => (Outcome::Unreadable, None),
            Read::Bad => {
                self.writable &= set_aside(&backup);
                (Outcome::Unreadable, None)
            }
            Read::Locked => {
                self.writable = false;
                (Outcome::Unreadable, None)
            }
        }
    }

    /// Returns once the disk has it, which can take a while. Nobody may have to wait for that behind a lock.
    pub fn save(&self, content: &[u8]) -> io::Result<Stamp> {
        if !self.writable {
            return Err(io::Error::other("the file could not be read, so it is not overwritten"));
        }
        if let Some(folder) = self.path.parent() {
            fs::create_dir_all(folder)?;
        }
        let new = self.beside(".tmp");
        let mut file = File::create(&new)?;
        file.write_all(content)?;
        file.sync_all()?;
        drop(file);
        let written = stamp(&new);
        retry(|| {
            if !self.path.exists() {
                return fs::rename(&new, &self.path);
            }
            let [path, new, backup] = [&self.path, &new, &self.beside(".bak")].map(|p| HSTRING::from(p.as_path()));
            unsafe { ReplaceFileW(&path, &new, &backup, REPLACEFILE_IGNORE_MERGE_ERRORS, None, None) }?;
            Ok(())
        })?;
        Ok(written)
    }
}

/// The content without a byte order mark.
pub fn text(content: &[u8]) -> &[u8] {
    content.strip_prefix(b"\xEF\xBB\xBF").unwrap_or(content)
}

fn set_aside(path: &Path) -> bool {
    let now = SystemTime::UNIX_EPOCH.elapsed().unwrap_or_default().as_secs();
    let mut name = path.as_os_str().to_owned();
    name.push(format!(".corrupt-{now}"));
    retry(|| fs::rename(path, &name)).is_ok()
}

/// Virus scanners and indexers hold files for a moment right after they were written.
pub fn retry<T>(mut action: impl FnMut() -> io::Result<T>) -> io::Result<T> {
    for _ in 0..8 {
        if let Ok(result) = action() {
            return Ok(result);
        }
        std::thread::sleep(Duration::from_millis(60));
    }
    action()
}

/// None when there is no such file, which is no failure where one is only read or deleted.
pub fn found<T>(result: io::Result<T>) -> io::Result<Option<T>> {
    match result {
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(None),
        result => result.map(Some),
    }
}

/// An empty folder for one test. The next run clears it.
#[cfg(test)]
pub fn test_folder(name: &str) -> PathBuf {
    let folder = Path::new(env!("CARGO_MANIFEST_DIR")).join("../target/test").join(name);
    let _ = fs::remove_dir_all(&folder);
    fs::create_dir_all(&folder).unwrap();
    folder
}

#[cfg(test)]
mod tests {
    use std::fs::OpenOptions;
    use std::os::windows::fs::OpenOptionsExt;

    use super::*;

    #[test]
    fn a_file_in_use_is_waited_for_and_never_replaced_by_its_backup() {
        let folder = test_folder("locked");
        let path = folder.join("settings.json");
        fs::write(&path, "now").unwrap();
        fs::write(folder.join("settings.json.bak"), "before").unwrap();
        let lock = || OpenOptions::new().read(true).share_mode(0).open(&path).unwrap();

        let held = lock();
        let other = std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(150));
            drop(held);
        });
        assert_eq!(SafeFile::new(path.clone()).load(|_| true), (Outcome::Loaded, Some(b"now".to_vec())));
        other.join().unwrap();

        let held = lock();
        let mut file = SafeFile::new(path.clone());
        assert_eq!(file.load(|_| true), (Outcome::Unreadable, None));
        drop(held);
        assert!(file.save(b"new").is_err());
        assert_eq!(fs::read(&path).unwrap(), b"now");
        assert_eq!(fs::read_dir(&folder).unwrap().count(), 2);
    }
}
