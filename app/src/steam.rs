use std::collections::{BTreeMap, HashMap};
use std::os::windows::ffi::OsStrExt;
use std::path::{Path, PathBuf};
use std::time::Duration;

use windows::Win32::Foundation::HANDLE;
use windows::Win32::Storage::FileSystem::{
    FILE_NOTIFY_CHANGE_FILE_NAME, FILE_NOTIFY_CHANGE_LAST_WRITE, FindCloseChangeNotification, FindFirstChangeNotificationW,
};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_SZ, RegGetValueW};
use windows::Win32::System::Threading::{INFINITE, WaitForMultipleObjects};
use windows::core::{PCWSTR, w};

use crate::launch::is_steam_running;

/// Steam writes several files in a row, and it writes again and again while it downloads.
const SETTLE: Duration = Duration::from_secs(1);
/// How often to look whether a library is back, on a drive that was unplugged for example.
const ABSENCE: Duration = Duration::from_secs(60);
/// Windows waits for no more at once.
const MOST: usize = 64;
/// Set in StateFlags once every file is there; it stays set while an update waits or loads.
const FULLY_INSTALLED: u32 = 4;
/// Uninstalled, paused and uninstalling: no game is on its way.
const AT_REST: u32 = 1 | 512 | 2048;

#[derive(Clone, Copy, Debug, PartialEq)]
enum State {
    Installed,
    Installing,
    Away,
}

/// The manifests in one library by file name, and how far their games are. None: it cannot be read right now.
type Manifests = BTreeMap<String, Option<State>>;

fn installed(manifests: &Manifests) -> impl Iterator<Item = &String> {
    manifests.iter().filter(|(_, state)| **state == Some(State::Installed)).map(|(name, _)| name)
}

/// What the watch has to say.
#[derive(Debug, PartialEq)]
pub enum News {
    /// A game was installed or removed.
    Changed,
    /// The Steam ids of all games that Steam is installing now.
    Installing(Vec<u32>),
}

/// Where Steam says it is. The variable CODEC_STEAM names another folder, a made-up one for example.
fn root() -> Option<PathBuf> {
    if let Some(other) = std::env::var_os("CODEC_STEAM").filter(|other| !other.is_empty()) {
        return Some(other.into());
    }
    let mut text = [0u16; 1024];
    let mut size = size_of_val(&text) as u32;
    let (key, name) = (w!("Software\\Valve\\Steam"), w!("SteamPath"));
    let read = unsafe { RegGetValueW(HKEY_CURRENT_USER, key, name, RRF_RT_REG_SZ, None, Some(text.as_mut_ptr() as _), Some(&mut size)) };
    let end = text.iter().position(|&unit| unit == 0)?;
    (read.is_ok() && end > 0).then(|| String::from_utf16_lossy(&text[..end]).into())
}

/// The quoted words of one line in Steam's files.
fn words(line: &str) -> Option<(&str, &str)> {
    let mut parts = line.trim().strip_prefix('"')?.strip_suffix('"')?.splitn(2, '"');
    let (name, rest) = (parts.next()?, parts.next()?);
    Some((name, rest.trim_start().strip_prefix('"')?))
}

/// The `steamapps` folder of every library.
fn libraries(root: &Path) -> Vec<PathBuf> {
    let main = root.join("steamapps");
    let list = std::fs::read(main.join("libraryfolders.vdf")).unwrap_or_default();
    let mut found = vec![main];
    for line in String::from_utf8_lossy(&list).lines() {
        if let Some((_, path)) = words(line).filter(|(name, _)| name.eq_ignore_ascii_case("path")) {
            let folder = Path::new(&path.replace("\\\\", "\\").replace('/', "\\")).join("steamapps");
            if !found.iter().any(|known| same(known, &folder)) {
                found.push(folder);
            }
        }
    }
    found
}

/// A made-up Steam always runs.
fn is_running() -> bool {
    cfg!(test) || std::env::var_os("CODEC_STEAM").is_some() || is_steam_running()
}

fn same(one: &Path, other: &Path) -> bool {
    let plain = |path: &Path| path.to_string_lossy().replace('/', "\\").to_lowercase();
    plain(one) == plain(other)
}

fn state(manifest: &Path) -> Option<State> {
    let content = std::fs::read(manifest).ok()?;
    let content = String::from_utf8_lossy(&content);
    let flags = content.lines().filter_map(words).find(|(name, _)| *name == "StateFlags")?.1;
    Some(match flags.parse::<u32>().ok()? {
        flags if flags & FULLY_INSTALLED != 0 => State::Installed,
        flags if flags & AT_REST != 0 => State::Away,
        _ => State::Installing,
    })
}

fn manifests(library: &Path) -> std::io::Result<Manifests> {
    let mut found = Manifests::new();
    for file in std::fs::read_dir(library)? {
        let file = file?;
        let name = file.file_name().to_string_lossy().to_lowercase();
        if name.starts_with("appmanifest_") && name.ends_with(".acf") {
            found.insert(name, state(&file.path()));
        }
    }
    Ok(found)
}

/// What was last seen of every library. One that cannot be reached keeps it, so its games do not count as removed.
#[derive(Default)]
struct Seen(HashMap<PathBuf, Manifests>);

impl Seen {
    /// Returns whether a game was installed or removed since the last look, and whether every library could be read.
    fn look(&mut self, libraries: &[PathBuf]) -> (bool, bool) {
        let (mut changed, mut whole) = (false, true);
        for library in libraries {
            match manifests(library) {
                Ok(mut now) => {
                    let before = self.0.get(library);
                    for (name, state) in &mut now {
                        whole &= state.is_some();
                        *state = state.or_else(|| *before?.get(name)?);
                    }
                    changed |= !before.is_some_and(|before| installed(before).eq(installed(&now)));
                    self.0.insert(library.clone(), now);
                }
                Err(_) => whole = false,
            }
        }
        (changed, whole)
    }

    fn installing(&self, libraries: &[PathBuf]) -> Vec<u32> {
        let manifests = libraries.iter().filter_map(|library| self.0.get(library)).flatten();
        let on_their_way = manifests.filter(|(_, state)| **state == Some(State::Installing));
        on_their_way.filter_map(|(name, _)| name.strip_prefix("appmanifest_")?.strip_suffix(".acf")?.parse().ok()).collect()
    }
}

/// Tells when something in one of the folders changes.
struct Bells(Vec<HANDLE>);

impl Bells {
    fn hang(folders: &[PathBuf]) -> Self {
        let bells = folders.iter().take(MOST).filter_map(|folder| {
            let path: Vec<u16> = folder.as_os_str().encode_wide().chain([0]).collect();
            let what = FILE_NOTIFY_CHANGE_FILE_NAME | FILE_NOTIFY_CHANGE_LAST_WRITE;
            unsafe { FindFirstChangeNotificationW(PCWSTR(path.as_ptr()), false, what) }.ok()
        });
        Self(bells.collect())
    }

    fn wait(&self, longest: Option<Duration>) {
        if self.0.is_empty() {
            return std::thread::sleep(longest.unwrap_or(ABSENCE));
        }
        unsafe { WaitForMultipleObjects(&self.0, false, longest.map_or(INFINITE, |time| time.as_millis() as u32)) };
    }
}

impl Drop for Bells {
    fn drop(&mut self) {
        for bell in &self.0 {
            let _ = unsafe { FindCloseChangeNotification(*bell) };
        }
    }
}

/// Tells whenever Steam begins or finishes installing a game or has removed one. Sleeps until Windows reports that
/// something in a library folder was written.
pub fn watch(tell: impl Fn(News) + Send + 'static) {
    std::thread::spawn(move || follow(root, tell));
}

fn follow(root: impl Fn() -> Option<PathBuf>, tell: impl Fn(News)) {
    let mut seen = Seen::default();
    let mut told = Vec::new();
    let mut is_first = true;
    loop {
        let folders = root().map(|root| libraries(&root)).unwrap_or_default();
        // Before looking, so that nothing slips through in between.
        let bells = Bells::hang(&folders);
        let (is_new, whole) = seen.look(&folders);
        if is_new && !is_first {
            tell(News::Changed);
        }
        is_first = false;
        // Steam leaves a download as it is when it ends, so as long as there is one, Steam has to be looked for too.
        let on_their_way = seen.installing(&folders);
        let is_left = !on_their_way.is_empty();
        let installing = if is_left && is_running() { on_their_way } else { Vec::new() };
        if installing != told {
            told = installing.clone();
            tell(News::Installing(installing));
        }
        bells.wait((is_left || !whole || bells.0.len() < folders.len() || folders.is_empty()).then_some(ABSENCE));
        std::thread::sleep(SETTLE);
    }
}

#[cfg(test)]
mod tests {
    use std::sync::mpsc;

    use super::*;
    use crate::file::test_folder;

    fn write(library: &Path, id: u32, flags: u32) {
        let content = format!("\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"StateFlags\"\t\t\"{flags}\"\n\t\"installdir\"\t\t\"Portal 2\"\n}}\n");
        std::fs::write(library.join(format!("appmanifest_{id}.acf")), content).unwrap();
    }

    /// A Steam with two library folders.
    fn steam(name: &str) -> (PathBuf, [PathBuf; 2]) {
        let root = test_folder(name);
        let folders = [root.join("steamapps"), root.join("Zweite Ü").join("steamapps")];
        for folder in &folders {
            std::fs::create_dir_all(folder).unwrap();
        }
        let path = |folder: &Path| folder.parent().unwrap().to_string_lossy().replace('\\', "\\\\");
        let list = format!("\"libraryfolders\"\n{{\n\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{}\"\n\t}}\n\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{}\"\n\t}}\n}}\n", path(&folders[0]), path(&folders[1]));
        std::fs::write(folders[0].join("libraryfolders.vdf"), list).unwrap();
        (root, folders)
    }

    #[test]
    fn us_012_only_a_finished_or_removed_game_counts_as_a_change() {
        let (root, folders) = steam("steam-look");
        assert_eq!(libraries(&root), folders);
        let mut seen = Seen::default();
        write(&folders[1], 620, 1026);
        seen.look(&folders);

        write(&folders[1], 620, 1026 | 1 << 20);
        assert_eq!(seen.look(&folders), (false, true));
        assert_eq!(seen.installing(&folders), [620]);
        write(&folders[1], 620, 1026 | 512);
        assert_eq!(seen.look(&folders), (false, true));
        assert!(seen.installing(&folders).is_empty());
        write(&folders[1], 620, 4);
        assert_eq!(seen.look(&folders), (true, true));
        assert!(seen.installing(&folders).is_empty());
        write(&folders[1], 620, 6);
        assert_eq!(seen.look(&folders), (false, true));

        std::fs::write(folders[1].join("appmanifest_620.acf"), "\"AppState\"\n{").unwrap();
        assert_eq!(seen.look(&folders), (false, false));
        write(&folders[1], 620, 4);
        assert_eq!(seen.look(&folders), (false, true));

        let away = root.join("away");
        std::fs::rename(folders[1].parent().unwrap(), &away).unwrap();
        assert_eq!(seen.look(&folders), (false, false));
        std::fs::rename(&away, folders[1].parent().unwrap()).unwrap();
        assert_eq!(seen.look(&folders), (false, true));

        std::fs::remove_file(folders[1].join("appmanifest_620.acf")).unwrap();
        assert_eq!(seen.look(&folders), (true, true));
    }

    #[test]
    fn us_012_a_change_in_any_library_is_told_within_seconds() {
        let (root, folders) = steam("steam-watch");
        let (tell, told) = mpsc::channel();
        std::thread::spawn(move || follow(move || Some(root.clone()), move |news| drop(tell.send(news))));
        assert!(told.recv_timeout(Duration::from_millis(300)).is_err());
        let next = || told.recv_timeout(Duration::from_secs(5)).unwrap();
        write(&folders[0], 620, 4);
        assert_eq!(next(), News::Changed);
        write(&folders[1], 400, 1026);
        assert_eq!(next(), News::Installing(vec![400]));
        write(&folders[1], 400, 4);
        assert_eq!((next(), next()), (News::Changed, News::Installing(vec![])));
        assert!(told.recv_timeout(Duration::from_millis(1500)).is_err());
    }
}
