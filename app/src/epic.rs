use std::collections::HashMap;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::path::{Path, PathBuf};
use std::time::{Duration, Instant, SystemTime};

use serde_json::Value;
use windows::Win32::Foundation::CloseHandle;
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, PROCESSENTRY32W, Process32FirstW, Process32NextW, TH32CS_SNAPPROCESS,
};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_SZ, RegGetValueW};
use windows::core::w;

use crate::bells::{ABSENCE, Bells};
use crate::install::{Install, Launcher, News, Pace, Tell};

/// Epic writes several files in a row.
const SETTLE: Duration = Duration::from_secs(1);
/// How often to measure a game that is being installed.
const PROGRESS: Duration = Duration::from_secs(2);
/// Measuring a game with many files takes its time, so it rests this many times as long in between.
const REST: u32 = 10;

/// Where the new launcher says it is. The variable CODEC_EPIC names another folder, a made-up one for example.
fn root() -> Option<PathBuf> {
    if let Some(other) = std::env::var_os("CODEC_EPIC").filter(|other| !other.is_empty()) {
        return Some(other.into());
    }
    let mut text = [0u16; 1024];
    let mut size = size_of_val(&text) as u32;
    let (key, name) = (w!("Software\\Epic Games\\EpicGamesLauncher"), w!("AppDataPath"));
    let read = unsafe { RegGetValueW(HKEY_CURRENT_USER, key, name, RRF_RT_REG_SZ, None, Some(text.as_mut_ptr() as _), Some(&mut size)) };
    let end = text.iter().position(|&unit| unit == 0)?;
    (read.is_ok() && end > 0).then(|| PathBuf::from(String::from_utf16_lossy(&text[..end]))).filter(|root| root.is_dir())
}

/// A made-up Epic always runs.
fn is_running() -> bool {
    if cfg!(test) || std::env::var_os("CODEC_EPIC").is_some() {
        return true;
    }
    let Ok(all) = (unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) }) else { return false };
    let mut process = PROCESSENTRY32W { dwSize: size_of::<PROCESSENTRY32W>() as u32, ..Default::default() };
    let mut more = unsafe { Process32FirstW(all, &mut process) };
    let mut found = false;
    while more.is_ok() && !found {
        let end = process.szExeFile.iter().position(|&unit| unit == 0).unwrap_or(process.szExeFile.len());
        let name = String::from_utf16_lossy(&process.szExeFile[..end]);
        found = Launcher::Epic.programs().iter().any(|program| name.eq_ignore_ascii_case(program));
        more = unsafe { Process32NextW(all, &mut process) };
    }
    let _ = unsafe { CloseHandle(all) };
    found
}

/// The files that say which games there are: the log of installations, the catalog and every account's list of owned games.
fn files(root: &Path) -> Vec<PathBuf> {
    let cache = root.join("cache").join("prod");
    let accounts = std::fs::read_dir(cache.join("account")).into_iter().flatten().flatten();
    let lists = accounts.map(|account| account.path().join("library-cache.json")).filter(|list| list.is_file());
    [root.join("installations.jsonl"), cache.join("catalog-cache.json")].into_iter().chain(lists).collect()
}

/// The folders those files are written in, and those of accounts that have no list yet.
fn folders(root: &Path) -> Vec<PathBuf> {
    let cache = root.join("cache").join("prod");
    let accounts = cache.join("account");
    let each = std::fs::read_dir(&accounts).into_iter().flatten().flatten().map(|account| account.path()).filter(|path| path.is_dir());
    [root.to_owned(), cache, root.join("download"), accounts].into_iter().chain(each).collect()
}

/// What was last seen of every file. The launcher writes some of them again and again without a change.
#[derive(Default)]
struct Seen(HashMap<PathBuf, (Option<SystemTime>, u64, u64)>);

impl Seen {
    /// Returns whether one of the files has a new content, and whether all could be read. One that could not keeps what was seen.
    fn look(&mut self, files: &[PathBuf]) -> (bool, bool) {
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

#[derive(Debug, PartialEq)]
struct Download {
    id: String,
    folder: PathBuf,
    total: u64,
    is_active: bool,
}

/// The first installs in the launcher's queue, wherever they are nested in it. A paused one is not on its way.
fn downloads(queue: &Value) -> Vec<Download> {
    let inside = |values: &mut dyn Iterator<Item = &Value>| values.flat_map(downloads).collect();
    match queue {
        Value::Array(all) => inside(&mut all.iter()),
        Value::Object(fields) => {
            let text = |name: &str| fields.get(name).and_then(Value::as_str);
            let (Some(kind), Some(state)) = (text("kind"), text("state")) else { return inside(&mut fields.values()) };
            let id = fields.get("app_id").and_then(|id| id.get("appName").and_then(Value::as_str));
            let (Some(id), "Install", "Active" | "Queued") = (id, kind, state) else { return Vec::new() };
            vec![Download {
                id: id.to_owned(),
                folder: text("dir").unwrap_or_default().into(),
                total: fields.get("expected_bytes").and_then(Value::as_u64).unwrap_or(0),
                is_active: state == "Active",
            }]
        }
        _ => Vec::new(),
    }
}

/// The bytes of a game that are there. Every file is asked by itself, because what its folder says about one that is
/// still being written is out of date.
fn measure(folder: &Path) -> u64 {
    let Ok(entries) = std::fs::read_dir(folder) else { return 0 };
    let sizes = entries.flatten().map(|entry| match entry.file_type() {
        Ok(kind) if kind.is_dir() => if entry.file_name() == ".egstore" { 0 } else { measure(&entry.path()) },
        Ok(kind) if kind.is_file() => std::fs::metadata(entry.path()).map_or(0, |file| file.len()),
        _ => 0,
    });
    sizes.sum()
}

/// Tells whenever the new launcher begins or finishes installing a game, has removed one or knows of a new one. Sleeps
/// until Windows reports that something in its folders was written.
pub fn watch(tell: Tell) {
    std::thread::spawn(move || follow(root, tell));
}

fn follow(root: impl Fn() -> Option<PathBuf>, tell: impl Fn(News)) {
    let mut seen = Seen::default();
    let mut queue = Value::Null;
    let mut told = Vec::new();
    let mut paces = HashMap::<String, Pace>::new();
    let mut measured = Vec::<Download>::new();
    let mut due = Instant::now();
    let mut is_first = true;
    loop {
        let root = root();
        let folders = root.as_deref().map(folders).unwrap_or_default();
        // Before looking, so that nothing slips through in between.
        let bells = Bells::hang(&folders);
        let files = root.as_deref().map(files).unwrap_or_default();
        let (is_new, whole) = seen.look(&files);
        if is_new && !is_first {
            tell(News::Changed);
        }
        is_first = false;
        if let Some(root) = &root {
            match std::fs::read(root.join("download").join("queue.json")) {
                Ok(content) => queue = serde_json::from_slice(&content).unwrap_or(queue),
                Err(error) if error.kind() == std::io::ErrorKind::NotFound => queue = Value::Null,
                Err(_) => {}
            }
        }
        // The queue stays as it is when the launcher ends, so as long as there is one, the launcher has to be looked for too.
        let on_their_way = downloads(&queue);
        let is_moving = !on_their_way.is_empty() && is_running();
        let begin = Instant::now();
        paces.retain(|id, _| on_their_way.iter().any(|game| game.id == *id));
        // A write in between rings the bells, but only a changed queue is a reason to measure early.
        let is_due = !is_moving || on_their_way != measured || begin >= due;
        let mut installing = if is_due { Vec::new() } else { told.clone() };
        for Download { id, folder, total, is_active } in on_their_way.iter().filter(|_| is_due && is_moving) {
            let done = measure(folder).min(*total);
            let speed = if *is_active { paces.entry(id.clone()).or_default().speed(Instant::now(), done) } else { 0 };
            let share = done as f64 / (*total).max(1) as f64;
            installing.push(Install { launcher: Launcher::Epic, id: id.clone(), done, total: *total, share, speed });
        }
        if is_due {
            due = Instant::now() + PROGRESS.max(begin.elapsed() * REST);
        }
        if installing != told {
            told = installing.clone();
            tell(News::Installing(installing));
        }
        let is_partial = !whole || bells.count() < folders.len() || folders.is_empty() || !on_their_way.is_empty();
        let is_active = is_moving && on_their_way.iter().any(|game| game.is_active);
        measured = if is_moving { on_their_way } else { Vec::new() };
        let rest = due.saturating_duration_since(Instant::now()).saturating_sub(SETTLE);
        bells.wait(if is_active { Some(rest) } else { is_partial.then_some(ABSENCE) });
        std::thread::sleep(SETTLE);
    }
}

#[cfg(test)]
mod tests {
    use std::sync::mpsc;

    use serde_json::json;

    use super::*;
    use crate::file::test_folder;

    fn entry(id: &str, kind: &str, state: &str, folder: &Path) -> Value {
        json!({ "app_id": { "namespace": "n", "appName": id }, "kind": kind, "state": state, "dir": folder, "expected_bytes": 1000 })
    }

    #[test]
    fn us_041_only_first_installs_that_move_are_on_their_way() {
        let folder = Path::new("D:\\Games\\Otter");
        let all = [("A", "Install", "Active"), ("B", "Install", "Queued"), ("C", "Install", "Paused"), ("D", "Update", "Active")];
        let all = all.map(|(id, kind, state)| entry(id, kind, state, folder));
        let found = |queue: Value| downloads(&queue).into_iter().map(|game| (game.id, game.total, game.is_active)).collect::<Vec<_>>();
        let expected = [("A".to_owned(), 1000, true), ("B".to_owned(), 1000, false)];
        assert_eq!(found(json!(all)), expected);
        assert_eq!(found(json!({ "version": 1, "operations": all })), expected);
        assert_eq!(found(json!({ "version": 1, "operations": [] })), []);
    }

    #[test]
    fn us_041_what_counts_as_installed_is_every_file_but_epics_own() {
        let folder = test_folder("epic-measure");
        for (name, size) in [("game.exe", 100), ("data\\big.pak", 300), (".egstore\\chunk", 5000)] {
            std::fs::create_dir_all(folder.join(name).parent().unwrap()).unwrap();
            std::fs::write(folder.join(name), vec![0; size]).unwrap();
        }
        assert_eq!(measure(&folder), 400);
        assert_eq!(measure(&folder.join("missing")), 0);
    }

    #[test]
    fn us_041b_the_list_of_an_account_that_signs_in_later_is_noticed() {
        let root = test_folder("epic-account");
        let accounts = root.join("cache").join("prod").join("account");
        std::fs::create_dir_all(&accounts).unwrap();
        std::fs::create_dir_all(root.join("download")).unwrap();
        std::fs::write(root.join("installations.jsonl"), "{\"header\":1}\n").unwrap();
        let (tell, told) = mpsc::channel();
        let place = root.clone();
        std::thread::spawn(move || follow(move || Some(place.clone()), move |news| drop(tell.send(news))));
        assert!(told.recv_timeout(Duration::from_millis(300)).is_err());

        std::fs::create_dir(accounts.join("two")).unwrap();
        std::thread::sleep(SETTLE * 2);
        std::fs::write(accounts.join("two").join("library-cache.json"), "{}").unwrap();
        assert_eq!(told.recv_timeout(Duration::from_secs(5)), Ok(News::Changed));
    }

    #[test]
    fn us_012_what_epic_does_is_told_within_seconds_and_only_once() {
        let root = test_folder("epic-watch");
        let (log, queue, game) = (root.join("installations.jsonl"), root.join("download").join("queue.json"), root.join("game"));
        for folder in [queue.parent().unwrap(), &root.join("cache").join("prod").join("account").join("one"), &game] {
            std::fs::create_dir_all(folder).unwrap();
        }
        std::fs::write(&log, "{\"header\":1}\n").unwrap();
        std::fs::write(&queue, "[]").unwrap();
        std::fs::write(root.join("cache").join("prod").join("catalog-cache.json"), "{}").unwrap();
        let (tell, told) = mpsc::channel();
        let place = root.clone();
        std::thread::spawn(move || follow(move || Some(place.clone()), move |news| drop(tell.send(news))));
        assert!(told.recv_timeout(Duration::from_millis(300)).is_err());
        let next = || told.recv_timeout(Duration::from_secs(5)).unwrap();

        std::fs::write(game.join("big.pak"), vec![0; 250]).unwrap();
        std::fs::write(&queue, json!([entry("Otter", "Install", "Active", &game)]).to_string()).unwrap();
        let at = |done, share| Install { launcher: Launcher::Epic, id: "Otter".into(), done, total: 1000, share, speed: 0 };
        assert_eq!(next(), News::Installing(vec![at(250, 0.25)]));
        std::fs::write(game.join("big.pak"), vec![0; 500]).unwrap();
        let News::Installing(installing) = next() else { panic!("the game is still on its way") };
        assert_eq!((installing[0].done, installing[0].share), (500, 0.5));

        std::fs::write(&queue, "[]").unwrap();
        std::fs::write(&log, "{\"header\":1}\n{\"installationId\":\"1\"}\n").unwrap();
        let last = loop {
            match next() {
                News::Installing(installing) if !installing.is_empty() => {}
                news => break news,
            }
        };
        let after = next();
        assert!([&last, &after].contains(&&News::Changed) && [&last, &after].contains(&&News::Installing(vec![])));
        std::fs::write(&log, "{\"header\":1}\n{\"installationId\":\"1\"}\n").unwrap();
        assert!(told.recv_timeout(Duration::from_millis(1500)).is_err());
    }
}
