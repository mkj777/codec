use std::fs::{self, File};
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::time::Duration;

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
        let read = |path: &Path| match fs::read(path) {
            Ok(content) if valid(text(&content)) => Read::Good(content),
            Err(error) if error.kind() == io::ErrorKind::NotFound => Read::Missing,
            _ => Read::Bad,
        };
        let main = read(&self.path);
        let missing = matches!(main, Read::Missing);
        match main {
            Read::Good(content) => return (Outcome::Loaded, Some(content)),
            Read::Bad => self.writable &= set_aside(&self.path),
            Read::Missing => {}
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
        }
    }

    pub fn save(&self, content: &[u8]) -> io::Result<()> {
        if !self.writable {
            return Err(io::Error::other("an unreadable file could not be set aside"));
        }
        if let Some(folder) = self.path.parent() {
            fs::create_dir_all(folder)?;
        }
        let new = self.beside(".tmp");
        let mut file = File::create(&new)?;
        file.write_all(content)?;
        file.sync_all()?;
        drop(file);
        retry(|| {
            if !self.path.exists() {
                return fs::rename(&new, &self.path);
            }
            let [path, new, backup] = [&self.path, &new, &self.beside(".bak")].map(|p| HSTRING::from(p.as_path()));
            unsafe { ReplaceFileW(&path, &new, &backup, REPLACEFILE_IGNORE_MERGE_ERRORS, None, None) }?;
            Ok(())
        })
    }
}

/// The content without a byte order mark.
pub fn text(content: &[u8]) -> &[u8] {
    content.strip_prefix(b"\xEF\xBB\xBF").unwrap_or(content)
}

fn set_aside(path: &Path) -> bool {
    let stamp = std::time::SystemTime::UNIX_EPOCH.elapsed().unwrap_or_default().as_secs();
    let mut name = path.as_os_str().to_owned();
    name.push(format!(".corrupt-{stamp}"));
    retry(|| fs::rename(path, &name)).is_ok()
}

/// Virus scanners and indexers hold files for a moment right after they were written.
fn retry(mut action: impl FnMut() -> io::Result<()>) -> io::Result<()> {
    for _ in 0..4 {
        if action().is_ok() {
            return Ok(());
        }
        std::thread::sleep(Duration::from_millis(60));
    }
    action()
}
