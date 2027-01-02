use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};
use std::time::{Duration, Instant};

use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_DWORD, RRF_RT_REG_SZ, RegGetValueW};
use windows::core::w;

use crate::bells::{ABSENCE, Bells};
use crate::contents::Contents;
use crate::download::{Amount, Downloads};
use crate::install::{Install, Launcher, News, Tell};
use crate::launch::is_steam_running;

/// Steam writes several files in a row, and it writes again and again while it downloads.
const SETTLE: Duration = Duration::from_secs(1);
/// How often to look how far a download is, for as long as it moves.
const PROGRESS: Duration = Duration::from_secs(2);
/// Steam looks up what a new licence contains some seconds later. After this time it only brings what it knows up to date.
const LOOKUP: Duration = Duration::from_secs(5 * 60);
/// Set in StateFlags once every file is there; it stays set while an update waits or loads.
const FULLY_INSTALLED: u32 = 4;
/// Uninstalled, paused and uninstalling: no game is on its way.
const AT_REST: u32 = 1 | 512 | 2048;

#[derive(Clone, Copy, Debug, PartialEq)]
enum State {
    Installed,
    Installing { total: Amount },
    Away,
}

/// The manifests in one library by file name, and how far their games are. None: it cannot be read right now.
type Manifests = BTreeMap<String, Option<State>>;

fn installed(manifests: &Manifests) -> impl Iterator<Item = &String> {
    manifests.iter().filter(|(_, state)| **state == Some(State::Installed)).map(|(name, _)| name)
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

/// The account that is signed in, by its number. Made-up accounts stand in registry.vdf.
fn account(root: &Path) -> Option<u32> {
    let id = if cfg!(test) || std::env::var_os("CODEC_STEAM").is_some() {
        let content = std::fs::read(root.join("registry.vdf")).ok()?;
        String::from_utf8_lossy(&content).lines().filter_map(words).find(|(name, _)| *name == "ActiveUser")?.1.parse().ok()?
    } else {
        let (mut id, mut size) = (0u32, size_of::<u32>() as u32);
        let (key, name) = (w!("Software\\Valve\\Steam\\ActiveProcess"), w!("ActiveUser"));
        let read = unsafe { RegGetValueW(HKEY_CURRENT_USER, key, name, RRF_RT_REG_DWORD, None, Some(&mut id as *mut u32 as _), Some(&mut size)) };
        read.ok().ok()?;
        id
    };
    (id != 0).then_some(id)
}

/// Where Steam keeps what its accounts may play: a folder for each account, and two for what it knows about packages and apps.
struct Shelves {
    accounts: Vec<PathBuf>,
    cache: PathBuf,
    apps: PathBuf,
}

impl Shelves {
    fn of(root: &Path) -> Self {
        let users = std::fs::read_dir(root.join("userdata")).into_iter().flatten().flatten();
        let cache = root.join("appcache");
        Self { accounts: users.map(|user| user.path()).filter(|user| user.is_dir()).collect(), apps: cache.join("appinfo"), cache }
    }

    /// The folders in which one of its files can change. One that is missing is no reason to look again and again.
    fn folders(&self, root: &Path) -> Vec<PathBuf> {
        let accounts = self.accounts.iter().map(|user| Some(user.join("config")).filter(|config| config.is_dir()).unwrap_or_else(|| user.clone()));
        let others = [root.join("userdata"), root.join("config"), self.cache.clone(), self.apps.clone()];
        others.into_iter().chain(accounts).filter(|folder| folder.is_dir()).collect()
    }

    fn licenses(&self) -> Vec<PathBuf> {
        let accounts = self.accounts.iter().map(|user| user.join("config").join("licensecache"));
        accounts.chain([self.cache.join("packageinfo.vdf")]).filter(|file| file.is_file()).collect()
    }

    fn apps(&self) -> Vec<PathBuf> {
        let spread = std::fs::read_dir(&self.apps).into_iter().flatten().flatten().map(|file| file.path());
        spread.chain([self.cache.join("appinfo.vdf")]).filter(|file| file.is_file()).collect()
    }
}

/// What was last seen of the games the accounts may play.
#[derive(Default)]
struct Rights {
    licenses: Contents,
    apps: Contents,
    account: Option<u32>,
    changed: Option<Instant>,
}

impl Rights {
    /// Returns whether there may be other games than before, and whether every file could be read.
    fn look(&mut self, root: &Path, shelves: &Shelves) -> (bool, bool) {
        let account = account(root).or(self.account);
        let (is_new, is_whole) = self.licenses.look(&shelves.licenses());
        let is_new = is_new || account != self.account;
        self.account = account;
        if is_new {
            self.changed = Some(Instant::now());
        }
        let (has_looked_up, knows_apps) = self.apps.look(&shelves.apps());
        (is_new || (has_looked_up && self.changed.is_some_and(|at| at.elapsed() < LOOKUP)), is_whole && knows_apps)
    }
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
    let number = |field: &str| content.lines().filter_map(words).find(|(name, _)| *name == field)?.1.parse::<u64>().ok();
    Some(match number("StateFlags")? as u32 {
        flags if flags & FULLY_INSTALLED != 0 => State::Installed,
        flags if flags & AT_REST != 0 => State::Away,
        _ => State::Installing {
            total: Amount { loaded: number("BytesToDownload").unwrap_or(0), placed: number("BytesToStage").unwrap_or(0) },
        },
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

    /// The games on their way, with the library each one goes to.
    fn installing<'a>(&self, libraries: &'a [PathBuf]) -> Vec<(&'a PathBuf, u32, Amount)> {
        let manifests = libraries.iter().filter_map(|library| Some((library, self.0.get(library)?)));
        let manifests = manifests.flat_map(|(library, manifests)| manifests.iter().map(move |(name, state)| (library, name, state)));
        let on_their_way = manifests.filter_map(|(library, name, state)| match *state {
            Some(State::Installing { total }) => {
                let id = name.strip_prefix("appmanifest_")?.strip_suffix(".acf")?.parse().ok()?;
                Some((library, id, total))
            }
            _ => None,
        });
        on_their_way.collect()
    }
}

/// Tells whenever Steam begins or finishes installing a game, has removed one or knows of a new one. Sleeps until Windows
/// reports that something in its folders was written.
pub fn watch(tell: Tell) {
    std::thread::spawn(move || follow(root, tell));
}

fn follow(root: impl Fn() -> Option<PathBuf>, tell: impl Fn(News)) {
    let mut seen = Seen::default();
    let mut rights = Rights::default();
    let mut told = Vec::new();
    let mut downloads = Downloads::default();
    let mut pause = PROGRESS;
    let mut is_first = true;
    loop {
        let steam = root();
        let folders = steam.as_deref().map(libraries).unwrap_or_default();
        // Before looking, so that nothing slips through in between.
        let shelves = steam.as_deref().map(Shelves::of);
        let others = steam.as_deref().zip(shelves.as_ref()).map(|(root, shelves)| shelves.folders(root)).unwrap_or_default();
        let bells = Bells::hang(&[folders.as_slice(), &others].concat());
        let (is_new, whole) = seen.look(&folders);
        let (has_rights, knows_rights) = steam.as_deref().zip(shelves.as_ref()).map_or((false, true), |(root, shelves)| rights.look(root, shelves));
        if is_first {
            rights.changed = None;
        } else if is_new || has_rights {
            tell(News::Changed);
        }
        is_first = false;
        // Steam leaves a download as it is when it ends, so as long as there is one, Steam has to be looked for too.
        let on_their_way = seen.installing(&folders);
        let is_left = !on_their_way.is_empty();
        downloads.keep(|id| on_their_way.iter().any(|game| game.1 == id));
        let mut installing = Vec::new();
        if is_left && is_running() {
            for (library, id, total) in on_their_way {
                let (done, speed) = downloads.done(steam.as_deref().unwrap_or(library), library, id);
                let share = (done.placed as f64 / total.placed.max(1) as f64).min(1.0);
                let (done, total) = (done.loaded.min(total.loaded), total.loaded);
                installing.push(Install { launcher: Launcher::Steam, id: id.to_string(), done, total, share, speed });
            }
        }
        // One that waits in Steam's queue is looked at less and less often.
        pause = if installing == told { (pause * 2).min(ABSENCE) } else { PROGRESS };
        if installing != told {
            told = installing.clone();
            tell(News::Installing(installing));
        }
        let is_partial = !whole || !knows_rights || bells.count() < folders.len() + others.len() || folders.is_empty();
        bells.wait(if is_left { Some(pause) } else { is_partial.then_some(ABSENCE) });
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
        let installing = |seen: &Seen| seen.installing(&folders).into_iter().map(|(_, id, total)| (id, total.loaded, total.placed)).collect::<Vec<_>>();
        write(&folders[1], 620, 1026);
        seen.look(&folders);

        write(&folders[1], 620, 1026 | 1 << 20);
        assert_eq!(seen.look(&folders), (false, true));
        assert_eq!(installing(&seen), [(620, 0, 0)]);
        let loading = "\"AppState\"\n{\n\t\"StateFlags\"\t\t\"1026\"\n\t\"BytesToDownload\"\t\t\"5000000000\"\n\t\"BytesToStage\"\t\t\"9000000000\"\n}\n";
        std::fs::write(folders[1].join("appmanifest_620.acf"), loading).unwrap();
        assert_eq!(seen.look(&folders), (false, true));
        assert_eq!(installing(&seen), [(620, 5_000_000_000, 9_000_000_000)]);
        write(&folders[1], 620, 1026 | 512);
        assert_eq!(seen.look(&folders), (false, true));
        assert!(installing(&seen).is_empty());
        write(&folders[1], 620, 4);
        assert_eq!(seen.look(&folders), (true, true));
        assert!(installing(&seen).is_empty());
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
        assert_eq!(next(), News::Installing(vec![Install { launcher: Launcher::Steam, id: "400".into(), done: 0, total: 0, share: 0.0, speed: 0 }]));
        write(&folders[1], 400, 4);
        assert_eq!((next(), next()), (News::Changed, News::Installing(vec![])));
        assert!(told.recv_timeout(Duration::from_millis(1500)).is_err());
    }

    #[test]
    fn us_061_a_new_licence_and_another_account_are_told_within_seconds_and_only_once() {
        let (root, _) = steam("steam-rights");
        let (config, cache) = (root.join("userdata").join("1001").join("config"), root.join("appcache"));
        for folder in [&config, &cache.join("appinfo"), &root.join("userdata").join("1002")] {
            std::fs::create_dir_all(folder).unwrap();
        }
        let apps = cache.join("appinfo").join("appinfo_00.vdf");
        let sign_in = |id: u32| std::fs::write(root.join("registry.vdf"), format!("\"Steam\"\n{{\n\t\"ActiveUser\"\t\t\"{id}\"\n}}\n")).unwrap();
        sign_in(1001);
        std::fs::write(config.join("licensecache"), "one").unwrap();
        std::fs::write(&apps, "one").unwrap();
        let (tell, told) = mpsc::channel();
        let place = root.clone();
        std::thread::spawn(move || follow(move || Some(place.clone()), move |news| drop(tell.send(news))));
        let is_quiet = |time| told.recv_timeout(Duration::from_millis(time)).is_err();
        let is_told = || told.recv_timeout(Duration::from_secs(5)) == Ok(News::Changed);
        assert!(is_quiet(300));

        std::fs::write(&apps, "brought up to date").unwrap();
        std::fs::write(config.join("localconfig.vdf"), "other").unwrap();
        assert!(is_quiet(1300));

        std::fs::write(config.join("licensecache"), "one, two").unwrap();
        assert!(is_told());
        std::fs::write(&apps, "one, two").unwrap();
        assert!(is_told());

        sign_in(0);
        sign_in(1002);
        std::fs::create_dir_all(root.join("userdata").join("1002").join("config")).unwrap();
        assert!(is_told() && is_quiet(1300));
    }
}
