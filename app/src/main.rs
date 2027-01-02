#![windows_subsystem = "windows"]

mod autostart;
mod battlenet;
mod bells;
mod calm;
mod contents;
mod core;
mod download;
mod focus;
mod epic;
mod file;
mod install;
mod launch;
mod library;
mod programs;
mod settings;
mod steam;

use std::cell::Cell;
use std::collections::BTreeMap;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::path::{Path, PathBuf};
use std::rc::Rc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, mpsc};
use std::thread::JoinHandle;

use serde_json::{Value, json};
use shell::{Closing, Interface, Messenger, Place, Shell};
use windows::Win32::UI::Shell::IsUserAnAdmin;

use crate::autostart::Autostart;
use crate::core::{Core, Data};
use crate::file::Outcome;
use crate::focus::Wish;
use crate::install::{Install, Launcher, News, Tell};
use crate::library::{Fields, Library};
use crate::settings::Settings;

const DATA_FOLDER: &str = "Sundown Library";
/// Where versions before 0.10.0 kept it. The library names its pictures by full path, so an existing folder stays in use.
const FORMER_DATA_FOLDER: &str = "Codec Game Library";
/// What earlier versions kept of a sign-in to Steam.
const FORMER_TOKEN: &str = "steam-token.dat";
/// Everything Sundown keeps in its data folder. A reset deletes exactly this, in this order.
const DATA_FOLDERS: [&str; 4] = ["Assets", "Cache", "Logs", "Pictures"];
const LOG: &str = "crash.log";
const DATA_FILES: [&str; 5] = [LOG, "scan-cache.json", FORMER_TOKEN, "settings.json", "library.json"];

/// The launchers Sundown follows while it runs, each with the variable that names a made-up one.
const FOLLOWED: [(Launcher, &str, fn(Tell)); 3] = [
    (Launcher::Steam, "CODEC_STEAM", steam::watch),
    (Launcher::Epic, "CODEC_EPIC", epic::watch),
    (Launcher::BattleNet, "CODEC_BATTLENET", battlenet::watch),
];

struct Arguments {
    data: PathBuf,
    background: bool,
}

fn default_folder() -> PathBuf {
    folder_in(&std::env::var_os("LOCALAPPDATA").map(PathBuf::from).unwrap_or_default())
}

fn folder_in(local: &Path) -> PathBuf {
    let former = local.join(FORMER_DATA_FOLDER);
    if former.is_dir() { former } else { local.join(DATA_FOLDER) }
}

impl Arguments {
    fn read() -> Self {
        let mut arguments = std::env::args_os().skip(1);
        let mut read = Self { data: default_folder(), background: false };
        while let Some(argument) = arguments.next() {
            match argument.to_str() {
                Some("--data-dir") => {
                    if let Some(folder) = arguments.next() {
                        read.data = std::path::absolute(&folder).unwrap_or(folder.into());
                    }
                }
                Some("--background") => read.background = true,
                _ => {}
            }
        }
        read
    }

    fn autostart(&self, instance: u32) -> Autostart {
        Autostart::new(Some(&*self.data).filter(|folder| *folder != default_folder()), instance)
    }
}

/// The interface and the core program: next to Sundown when it is installed, else where the repository builds them.
fn parts() -> (PathBuf, PathBuf) {
    let program = std::env::current_exe().unwrap_or_default();
    let beside = program.parent().unwrap_or(Path::new("."));
    if beside.join("ui/app.js").exists() {
        return (beside.join("ui"), beside.join("sundown-core.exe"));
    }
    let repository = Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
    (repository.join("ui/dist"), repository.join("target/core/sundown-core.exe"))
}

struct App {
    data: Arc<Data>,
    core: Core,
    messenger: Messenger,
    autostart: Autostart,
    first: Cell<Option<Value>>,
    /// The games that each launcher is installing now.
    installing: Arc<Mutex<BTreeMap<Launcher, Vec<Install>>>>,
    back: Arc<focus::Return>,
    /// True from the start of a reset until the new page takes over, or until the reset failed.
    resetting: Arc<AtomicBool>,
    deletion: Cell<Option<JoinHandle<()>>>,
}

impl App {
    fn invoke(&self, name: &str, value: Value) -> Option<Value> {
        let text = |field: &str| value.get(field).and_then(Value::as_str).unwrap_or_default();
        let game = |id: &str| self.data.library.lock().unwrap().game(id);
        match name {
            "start" => {
                let mut first = self.first.take()?;
                first["installing"] = json!(self.installing.lock().unwrap().values().flatten().collect::<Vec<_>>());
                Some(first)
            }
            "game" => {
                let id = value.as_str()?.to_owned();
                let game = game(&id)?;
                let mut answer = Value::Object(game.clone());
                answer["Uninstalls"] = launch::uninstalls(&game).into();
                self.answer_later(move || Some(json!({ "on": "launch", "id": id, "state": launch::state(&game) })));
                Some(answer)
            }
            "patch" => {
                let set = value.get("set")?.as_object()?;
                self.data.library.lock().unwrap().change(text("id"), set);
                self.core.inform(&json!({ "do": "patch", "id": text("id"), "set": set }));
                self.data.save_soon();
                None
            }
            "settings" => {
                let mut set = value.as_object()?.clone();
                if let Some(on) = set.remove("StartWithWindows").as_ref().and_then(Value::as_bool) {
                    self.autostart.set(on);
                }
                self.data.settings.lock().unwrap().change(&set);
                self.data.save_soon();
                None
            }
            "core" => {
                self.core.send(&value);
                None
            }
            "play" => {
                let id = value.as_str()?.to_owned();
                let quiet = {
                    let settings = self.data.settings.lock().unwrap();
                    settings.text("SteamClientPath").filter(|_| settings.is("LaunchSteamSilent")).map(str::to_owned)
                };
                let game = game(&id);
                let (back, window) = (self.back.clone(), shell::window());
                self.answer_later(move || {
                    if let Some(game) = game.as_ref().and_then(launch::installs) {
                        back.expect(Wish::Install, game, &id, window);
                    }
                    let mut answer = launch::play(game.as_ref(), quiet.as_deref());
                    answer["on"] = "played".into();
                    answer["id"] = id.into();
                    Some(answer)
                });
                None
            }
            "uninstall" => {
                let id = value.as_str()?.to_owned();
                let game = game(&id)?;
                let (back, window) = (self.back.clone(), shell::window());
                self.answer_later(move || {
                    if let Some(asked) = launch::leaves(&game) {
                        back.expect(Wish::Uninstall, asked, &id, window);
                    }
                    let mut answer = launch::uninstall(&game);
                    answer["on"] = "uninstall".into();
                    Some(answer)
                });
                None
            }
            "open" => Some(launch::open(value.as_str()?).into()),
            "folder" => {
                let game = game(value.as_str()?);
                self.answer_later(move || {
                    let folder = game.and_then(|game| launch::folder(&game));
                    let is_open = folder.is_some_and(|folder| launch::open(&folder.to_string_lossy()));
                    (!is_open).then(|| json!({ "on": "no-folder" }))
                });
                None
            }
            "pick" => {
                self.pick(text("what").to_owned(), game(text("game")));
                None
            }
            "quit" => {
                self.messenger.quit();
                None
            }
            "reset" => {
                self.reset();
                None
            }
            "start-over" => {
                self.resetting.store(false, Ordering::SeqCst);
                let mut first = greeting(&self.data, &self.autostart, json!([]), Outcome::Missing);
                first["afterReset"] = true.into();
                self.first.set(Some(first));
                self.messenger.rebuild();
                None
            }
            _ => None,
        }
    }

    /// Does off the window's thread what may wait for a game's drive or for Windows, and sends what it says.
    fn answer_later(&self, work: impl FnOnce() -> Option<Value> + Send + 'static) {
        let messenger = self.messenger.clone();
        std::thread::spawn(move || {
            if let Some(answer) = work() {
                messenger.send(answer.to_string());
            }
        });
    }

    /// Answers later with a `picked` message, because the dialog stays open as long as the player likes.
    fn pick(&self, what: String, game: Option<Fields>) {
        let (messenger, owner) = (self.messenger.clone(), shell::window());
        std::thread::spawn(move || {
            let folder = game.and_then(|game| launch::folder(&game));
            let (title, kind, pattern) = match what.as_str() {
                "script" => ("Choose a launch script", "Scripts and shortcuts", "*.bat;*.cmd;*.lnk;*.url;*.exe"),
                _ => ("Choose a game", "Programs", "*.exe"),
            };
            let path = launch::pick(owner, title, kind, pattern, folder.as_deref());
            let folder = path.as_ref().and_then(|path| path.parent()).map(Path::to_owned);
            messenger.send(json!({ "on": "picked", "what": what, "path": path, "folder": folder }).to_string());
        });
    }

    /// Deletes what Sundown has stored while the window stays. The interface hears how it went.
    fn reset(&self) {
        if self.resetting.swap(true, Ordering::SeqCst) {
            return;
        }
        let (data, core, resetting) = (self.data.clone(), self.core.clone(), self.resetting.clone());
        let (autostart, messenger) = (self.autostart.clone(), self.messenger.clone());
        let deletion = std::thread::spawn(move || {
            core.end();
            // A reset that fails keeps what changed a moment ago.
            data.save();
            let erased = data.start_over(|| stored(&data.folder).iter().try_for_each(|path| delete(path)));
            let on = match erased {
                Ok(()) => {
                    autostart.set(false);
                    "reset-done"
                }
                Err(error) => {
                    shell::report("reset", error);
                    resetting.store(false, Ordering::SeqCst);
                    "reset-failed"
                }
            };
            core.resume();
            messenger.send(json!({ "on": on }).to_string());
        });
        self.deletion.set(Some(deletion));
    }
}

/// What the interface starts from.
fn greeting(data: &Data, autostart: &Autostart, games: Value, outcome: Outcome) -> Value {
    let mut known = data.settings.lock().unwrap().values().clone();
    known.insert("StartWithWindows".into(), autostart.is_on().into());
    json!({
        "games": games,
        "settings": known,
        "outcome": outcome.name(),
        "administrator": unsafe { IsUserAnAdmin().as_bool() },
        "version": option_env!("CODEC_VERSION"),
        "quiet": std::env::var_os("CODEC_QUIET").is_some(),
        "still": !shell::are_animations_on(),
    })
}

fn place(settings: &Settings) -> Option<Place> {
    let number = |name: &str| settings.values().get(name).and_then(Value::as_f64);
    Some(Place {
        x: number("WindowX")? as i32,
        y: number("WindowY")? as i32,
        width: number("WindowWidth")?,
        height: number("WindowHeight")?,
        maximized: settings.is("WindowMaximized"),
    })
}

/// What Sundown keeps in its data folder, and nothing else that may lie there. The library comes last, so Sundown can go
/// on with it when something before it cannot be deleted.
fn stored(folder: &Path) -> Vec<PathBuf> {
    let files: Vec<_> = std::fs::read_dir(folder).into_iter().flatten().flatten().collect();
    let named = |name| files.iter().filter(move |file| file.file_name().to_string_lossy().starts_with(name));
    let folders = DATA_FOLDERS.iter().map(|name| folder.join(name));
    folders.chain(DATA_FILES.into_iter().flat_map(named).map(|file| file.path())).collect()
}

fn delete(path: &Path) -> std::io::Result<()> {
    let delete = || if path.is_dir() { std::fs::remove_dir_all(path) } else { std::fs::remove_file(path) };
    file::retry(|| file::found(delete())).map(|_| ())
}

/// What ends the work without a window: it is done, or the player opened or quit Sundown.
#[derive(PartialEq)]
enum Step {
    Done,
    Leave,
}

/// Does without a window what a start does: once the computer is calm it looks for new games and keeps the library
/// up to date. True when the player opens Sundown, false when they quit it.
fn wait_in_background(folder: &Path, instance: u32) -> bool {
    let (stop, stopped) = mpsc::channel();
    let work = std::thread::spawn({
        let (stop, folder) = (stop.clone(), folder.to_owned());
        move || {
            if !calm::wait(&stopped) {
                return;
            }
            let (library, outcome, _) = Library::open(&folder.join("library.json"));
            let settings = Settings::open(&folder.join("settings.json"));
            if outcome == Outcome::Unreadable || !settings.is("OnboardingCompleted") {
                return;
            }
            let scan = settings.is("ScanOnStartup");
            let data = Data::new(folder, library, settings);
            let done = move |message: String| {
                if message == core::IDLE {
                    let _ = stop.send(Step::Done);
                }
            };
            let core = Core::new(parts().1, data.clone(), Arc::new(done));
            core.send(&json!({ "do": "maintain", "scan": scan }));
            while stopped.recv() == Ok(Step::Done) && core.comes_back() {}
            core.stop();
            data.save();
        }
    });
    let open = shell::wait_in_tray("Sundown", instance);
    let _ = stop.send(Step::Leave);
    let _ = work.join();
    open
}

/// Steam's own files tell which games there are, so the key of a former sign-in to Steam has no use any more.
fn forget_sign_in(folder: &Path) -> JoinHandle<()> {
    let token = folder.join(FORMER_TOKEN);
    std::thread::spawn(move || drop(std::fs::remove_file(token)))
}

fn main() {
    let arguments = Arguments::read();
    shell::report_to(arguments.data.join(LOG));
    // The installer runs the program once around every install, update and removal and waits for it to end.
    if let Some(step) = std::env::args().find(|argument| argument.starts_with("--veloapp-")) {
        if step == "--veloapp-uninstall" {
            arguments.autostart(0).set(false);
            for path in stored(&arguments.data) {
                let _ = delete(&path);
            }
            // Only goes when it is empty.
            let _ = std::fs::remove_dir(&arguments.data);
        }
        return;
    }
    let mut hasher = DefaultHasher::new();
    arguments.data.to_string_lossy().to_lowercase().hash(&mut hasher);
    let instance = hasher.finish() as u32 | 1;
    if !shell::claim(instance, !arguments.background) {
        return;
    }
    forget_sign_in(&arguments.data);
    if arguments.background && !wait_in_background(&arguments.data, instance) {
        return;
    }
    shell::prepare();

    let (library, outcome, games) = Library::open(&arguments.data.join("library.json"));
    let settings = Settings::open(&arguments.data.join("settings.json"));
    let place = place(&settings);
    let background = if settings.text("Theme") == Some("Codec") { [0x1c, 0x1a, 0x17] } else { [0x1e, 0x1e, 0x20] };
    let games: Value = serde_json::from_str(&games).unwrap_or_default();
    let autostart = arguments.autostart(instance);

    let shell = Shell::new();
    let messenger = shell.messenger();
    let (interface, core) = parts();
    let pictures = arguments.data.join("Pictures");
    let data = Data::new(arguments.data, library, settings);
    let first = greeting(&data, &autostart, games, outcome);
    let listener = messenger.clone();
    let back = Arc::<focus::Return>::default();
    let hearing = back.clone();
    let tell = move |message: String| {
        hearing.heard(&message);
        listener.send(message);
    };
    let core = Core::new(core, data.clone(), Arc::new(tell));
    let installing = Arc::<Mutex<BTreeMap<Launcher, Vec<Install>>>>::default();
    for (launcher, made_up, watch) in FOLLOWED {
        // A session for pictures or measurements only follows a launcher that was made up for it.
        if std::env::var_os("CODEC_QUIET").is_some() && std::env::var_os(made_up).is_none() {
            continue;
        }
        let (core, messenger, installing, back) = (core.clone(), messenger.clone(), installing.clone(), back.clone());
        watch(Box::new(move |news| match news {
            News::Changed => core.send(&json!({ "do": "installs", "launcher": launcher })),
            News::Installing(games) => {
                installing.lock().unwrap().insert(launcher, games.clone());
                back.started(&games);
                messenger.send(json!({ "on": "installing", "launcher": launcher, "games": games }).to_string());
            }
        }));
    }
    let app = Rc::new(App { data, core, messenger, autostart, first: Cell::new(Some(first)), installing, back, resetting: Arc::default(), deletion: Cell::default() });
    let (closing, leaving) = (app.clone(), app.clone());

    shell.run(shell::Config {
        title: "Sundown",
        instance,
        size: (1280.0, 760.0),
        min_size: (980.0, 620.0),
        place,
        background,
        fonts: vec![
            include_bytes!("../../Codec.Avalonia/Assets/fonts/Nunito-Medium.ttf"),
            include_bytes!("../../Codec.Avalonia/Assets/fonts/Nunito-SemiBold.ttf"),
            include_bytes!("../../Codec.Avalonia/Assets/fonts/Nunito-Bold.ttf"),
        ],
        interface: Interface::Folder(interface),
        pictures: app.data.folder.clone(),
        picture_copies: pictures,
        invoke: Rc::new(move |name, value| {
            let value = serde_json::from_str(value).unwrap_or_default();
            app.invoke(name, value).map(|answer| answer.to_string())
        }),
        closing: Box::new(move || {
            // Leaving now would cut the deletion in half.
            if closing.resetting.load(Ordering::SeqCst) {
                return Closing::Stay;
            }
            match closing.data.settings.lock().unwrap().values().get("CloseToTray").and_then(Value::as_bool) {
                Some(true) => Closing::Hide,
                Some(false) => Closing::Quit,
                None => {
                    closing.messenger.send(json!({ "on": "closing" }).to_string());
                    Closing::Stay
                }
            }
        }),
        leaving: Rc::new(move |place| {
            let mut set = Fields::new();
            set.insert("WindowX".into(), place.x.into());
            set.insert("WindowY".into(), place.y.into());
            set.insert("WindowWidth".into(), place.width.into());
            set.insert("WindowHeight".into(), place.height.into());
            set.insert("WindowMaximized".into(), place.maximized.into());
            if let Some(deletion) = leaving.deletion.take() {
                let _ = deletion.join();
            }
            leaving.core.stop();
            leaving.data.settings.lock().unwrap().change(&set);
            leaving.data.save();
        }),
    });
}

#[cfg(test)]
mod tests {
    use std::fs::OpenOptions;
    use std::os::windows::fs::OpenOptionsExt;

    use super::*;

    #[test]
    fn us_073_a_reset_stops_at_a_file_in_use_and_deletes_the_library_last() {
        let folder = file::test_folder("reset");
        std::fs::create_dir_all(folder.join("Assets/a")).unwrap();
        for name in ["Assets/a/cover.jpg", "crash.log", "library.json", "library.json.bak", "settings.json", "notes.txt"] {
            std::fs::write(folder.join(name), "here").unwrap();
        }
        let erase = || stored(&folder).iter().try_for_each(|path| delete(path));

        let held = OpenOptions::new().read(true).share_mode(0).open(folder.join("settings.json")).unwrap();
        assert!(erase().is_err());
        assert!(folder.join("library.json").exists());

        drop(held);
        erase().unwrap();
        let left: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|file| file.unwrap().file_name()).collect();
        assert_eq!(left, ["notes.txt"]);
    }

    #[test]
    fn us_060_the_key_of_a_former_sign_in_goes_and_nothing_else() {
        let folder = file::test_folder("former-token");
        for name in [FORMER_TOKEN, "settings.json", "library.json"] {
            std::fs::write(folder.join(name), "1").unwrap();
        }
        forget_sign_in(&folder).join().unwrap();
        forget_sign_in(&folder).join().unwrap();
        let left: Vec<_> = std::fs::read_dir(&folder).unwrap().map(|file| file.unwrap().file_name()).collect();
        assert_eq!(left, ["library.json", "settings.json"]);
    }

    #[test]
    fn us_101_a_library_from_before_the_new_name_stays_in_use() {
        let local = file::test_folder("former");
        assert_eq!(folder_in(&local), local.join(DATA_FOLDER));
        std::fs::create_dir_all(local.join(FORMER_DATA_FOLDER)).unwrap();
        assert_eq!(folder_in(&local), local.join(FORMER_DATA_FOLDER));
    }

    #[test]
    fn us_080_only_the_first_start_gets_a_library() {
        let (one, other) = (std::process::id(), !std::process::id());
        assert!(shell::claim(one, true));
        assert!(!shell::claim(one, false));
        assert!(shell::claim(other, false));
    }
}
