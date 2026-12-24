#![windows_subsystem = "windows"]

mod core;
mod file;
mod launch;
mod library;
mod settings;

use std::cell::Cell;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::path::{Path, PathBuf};
use std::rc::Rc;
use std::sync::Arc;

use serde_json::{Value, json};
use shell::{Closing, Interface, Messenger, Place, Shell};
use windows::Win32::UI::Shell::IsUserAnAdmin;
use windows::Win32::UI::WindowsAndMessaging::{SPI_GETCLIENTAREAANIMATION, SystemParametersInfoW};
use windows::core::BOOL;

use crate::core::{Core, Data};
use crate::library::{Fields, Library};
use crate::settings::Settings;

const DATA_FOLDER: &str = "Codec Game Library";
/// Everything Codec keeps in its data folder. A reset deletes exactly this.
const DATA_FOLDERS: [&str; 4] = ["Assets", "Cache", "Logs", "Pictures"];
const LOG: &str = "crash.log";
const DATA_FILES: [&str; 5] = ["library.json", "settings.json", "scan-cache.json", "steam-token.dat", LOG];

struct Arguments {
    data: PathBuf,
    after: Option<u32>,
}

impl Arguments {
    fn read() -> Self {
        let mut arguments = std::env::args_os().skip(1);
        let local = std::env::var_os("LOCALAPPDATA").map(PathBuf::from).unwrap_or_default();
        let mut read = Self { data: local.join(DATA_FOLDER), after: None };
        while let Some(argument) = arguments.next() {
            match argument.to_str() {
                Some("--data-dir") => {
                    if let Some(folder) = arguments.next() {
                        read.data = std::path::absolute(&folder).unwrap_or(folder.into());
                    }
                }
                Some("--after") => read.after = arguments.next().and_then(|id| id.to_str()?.parse().ok()),
                _ => {}
            }
        }
        read
    }
}

/// The interface and the core program: next to Codec when it is installed, else where the repository builds them.
fn parts() -> (PathBuf, PathBuf) {
    let program = std::env::current_exe().unwrap_or_default();
    let beside = program.parent().unwrap_or(Path::new("."));
    if beside.join("ui/app.js").exists() {
        return (beside.join("ui"), beside.join("codec-core.exe"));
    }
    let repository = Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
    (repository.join("ui/dist"), repository.join("target/core/codec-core.exe"))
}

struct App {
    data: Arc<Data>,
    core: Core,
    messenger: Messenger,
    first: Cell<Option<Value>>,
}

impl App {
    fn invoke(&self, name: &str, value: Value) -> Option<Value> {
        let text = |field: &str| value.get(field).and_then(Value::as_str).unwrap_or_default();
        let game = |id: &str| self.data.library.lock().unwrap().game(id);
        match name {
            "start" => self.first.take(),
            "game" => {
                let mut game = game(value.as_str()?)?;
                let state = launch::state(&game);
                game.insert("Launch".into(), state.into());
                Some(Value::Object(game))
            }
            "patch" => {
                let set = value.get("set")?.as_object()?;
                self.data.library.lock().unwrap().change(text("id"), set);
                self.core.inform(&json!({ "do": "patch", "id": text("id"), "set": set }));
                self.data.save_soon();
                None
            }
            "settings" => {
                self.data.settings.lock().unwrap().change(value.as_object()?);
                None
            }
            "core" => {
                self.core.send(&value);
                None
            }
            "play" => {
                let settings = self.data.settings.lock().unwrap();
                let quiet = settings.text("SteamClientPath").filter(|_| settings.is("LaunchSteamSilent"));
                Some(launch::play(&game(value.as_str()?)?, quiet))
            }
            "open" => Some(launch::open(value.as_str()?).into()),
            "folder" => {
                let folder = game(value.as_str()?).and_then(|game| launch::folder(&game));
                Some(folder.is_some_and(|folder| launch::open(&folder.to_string_lossy())).into())
            }
            "pick" => {
                self.pick(text("what").to_owned(), game(text("game")).and_then(|game| launch::folder(&game)));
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
            _ => None,
        }
    }

    /// Answers later with a `picked` message, because the dialog stays open as long as the player likes.
    fn pick(&self, what: String, folder: Option<PathBuf>) {
        let (messenger, owner) = (self.messenger.clone(), shell::window());
        std::thread::spawn(move || {
            let (title, kind, pattern) = match what.as_str() {
                "script" => ("Choose a launch script", "Scripts and shortcuts", "*.bat;*.cmd;*.ps1;*.lnk;*.url;*.exe"),
                _ => ("Choose a game", "Programs", "*.exe"),
            };
            let path = launch::pick(owner, title, kind, pattern, folder.as_deref());
            let folder = path.as_ref().and_then(|path| path.parent()).map(Path::to_owned);
            messenger.send(json!({ "on": "picked", "what": what, "path": path, "folder": folder }).to_string());
        });
    }

    fn reset(&self) {
        self.core.stop();
        let (data, messenger) = (self.data.clone(), self.messenger.clone());
        std::thread::spawn(move || {
            erase(&data.folder);
            let program = std::env::current_exe().unwrap_or_default();
            let id = std::process::id().to_string();
            let next = std::process::Command::new(program).arg("--data-dir").arg(&data.folder).args(["--after", &id]).spawn();
            match next {
                Ok(_) => std::process::exit(0),
                Err(error) => messenger.send(json!({ "on": "reset-failed", "error": error.to_string() }).to_string()),
            }
        });
    }
}

fn are_animations_on() -> bool {
    let mut on = BOOL(1);
    let _ = unsafe { SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, Some(&mut on as *mut _ as _), Default::default()) };
    on.as_bool()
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

/// Deletes what Codec keeps in its data folder, and nothing else that may lie there.
fn erase(folder: &Path) {
    for name in DATA_FOLDERS {
        let _ = std::fs::remove_dir_all(folder.join(name));
    }
    for file in std::fs::read_dir(folder).into_iter().flatten().flatten() {
        if DATA_FILES.iter().any(|name| file.file_name().to_string_lossy().starts_with(name)) {
            let _ = std::fs::remove_file(file.path());
        }
    }
}

fn main() {
    let arguments = Arguments::read();
    shell::report_to(arguments.data.join(LOG));
    // The installer runs the program once around every install, update and removal and waits for it to end.
    if let Some(step) = std::env::args().find(|argument| argument.starts_with("--veloapp-")) {
        if step == "--veloapp-uninstall" {
            erase(&arguments.data);
        }
        return;
    }
    if let Some(process) = arguments.after {
        shell::wait_for(process);
    }
    let mut hasher = DefaultHasher::new();
    arguments.data.to_string_lossy().to_lowercase().hash(&mut hasher);
    let instance = hasher.finish() as u32 | 1;
    if shell::reach_running(instance) {
        return;
    }
    shell::prepare();

    let (library, outcome, games) = Library::open(&arguments.data.join("library.json"));
    let settings = Settings::open(&arguments.data.join("settings.json"));
    let place = place(&settings);
    let background = if settings.text("Theme") == Some("Classic") { [0x20, 0x20, 0x20] } else { [0x1c, 0x1a, 0x17] };
    let token = arguments.data.join("steam-token.dat");
    let games: Value = serde_json::from_str(&games).unwrap_or_default();
    let first = json!({
        "games": games,
        "settings": settings.values(),
        "outcome": outcome.name(),
        "administrator": unsafe { IsUserAnAdmin().as_bool() },
        "steam": token.exists(),
        "version": option_env!("CODEC_VERSION"),
        "quiet": std::env::var_os("CODEC_QUIET").is_some(),
        "still": !are_animations_on(),
    });

    let shell = Shell::new();
    let messenger = shell.messenger();
    let (interface, core) = parts();
    let pictures = arguments.data.join("Pictures");
    let data = Data::new(arguments.data, library, settings);
    let core = Core::new(core, data.clone(), messenger.clone());
    let app = Rc::new(App { data, core, messenger, first: Cell::new(Some(first)) });
    let (closing, leaving) = (app.clone(), app.clone());

    shell.run(shell::Config {
        title: "Codec",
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
            match closing.data.settings.lock().unwrap().values().get("CloseToTray").and_then(Value::as_bool) {
                Some(true) => Closing::Hide,
                Some(false) => Closing::Quit,
                None => {
                    closing.messenger.send(json!({ "on": "closing" }).to_string());
                    Closing::Stay
                }
            }
        }),
        leaving: Box::new(move |place| {
            let mut set = Fields::new();
            set.insert("WindowX".into(), place.x.into());
            set.insert("WindowY".into(), place.y.into());
            set.insert("WindowWidth".into(), place.width.into());
            set.insert("WindowHeight".into(), place.height.into());
            set.insert("WindowMaximized".into(), place.maximized.into());
            leaving.core.stop();
            leaving.data.settings.lock().unwrap().change(&set);
            leaving.data.save();
        }),
    });
}
