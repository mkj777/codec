use std::io::{BufRead, BufReader, Read, Write};
use std::os::windows::process::CommandExt;
use std::path::PathBuf;
use std::process::{Child, Command, Stdio};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use serde_json::Value;
use windows::Win32::System::Threading::{BELOW_NORMAL_PRIORITY_CLASS, CREATE_NO_WINDOW};

use crate::calm;
use crate::library::{self, Library, listed};
use crate::settings::{self, Settings};

/// Everything on disk that the interface and the core process both change.
pub struct Data {
    pub folder: PathBuf,
    pub library: Mutex<Library>,
    pub settings: Mutex<Settings>,
    saving: Mutex<()>,
    is_due: Mutex<bool>,
}

impl Data {
    pub fn new(folder: PathBuf, library: Library, settings: Settings) -> Arc<Self> {
        let (library, settings) = (Mutex::new(library), Mutex::new(settings));
        Arc::new(Self { folder, library, settings, saving: Mutex::default(), is_due: Mutex::default() })
    }

    /// Returns once everything is on the disk, or false when something could not be written.
    pub fn save(&self) -> bool {
        let _turn = self.saving.lock().unwrap();
        let saved = [("settings", settings::save(&self.settings)), ("library", library::save(&self.library))];
        saved.into_iter().fold(true, |all, (name, saved)| match saved {
            Ok(()) => all,
            Err(error) => {
                shell::report(name, error);
                false
            }
        })
    }

    /// Runs `erase` while nothing is written, then knows only what the folder holds afterwards.
    pub fn start_over(&self, erase: impl FnOnce() -> std::io::Result<()>) -> std::io::Result<()> {
        let _turn = self.saving.lock().unwrap();
        erase()?;
        *self.library.lock().unwrap() = Library::open(&self.folder.join("library.json")).0;
        *self.settings.lock().unwrap() = Settings::open(&self.folder.join("settings.json"));
        Ok(())
    }

    /// Saves what comes within the next moment in one go, off the calling thread. When another program holds a file,
    /// it tries again a few times.
    pub fn save_soon(self: &Arc<Self>) {
        if std::mem::replace(&mut *self.is_due.lock().unwrap(), true) {
            return;
        }
        let data = self.clone();
        std::thread::spawn(move || {
            for pause in TRIES {
                std::thread::sleep(pause);
                *data.is_due.lock().unwrap() = false;
                if data.save() {
                    return;
                }
            }
        });
    }
}

#[derive(Default)]
struct Line {
    input: Option<Box<dyn Write + Send>>,
    process: Option<Child>,
    /// Commands that reached a process which was about to end. They are older than the waiting ones.
    returned: Vec<String>,
    waiting: Vec<String>,
    active: bool,
    stopped: bool,
    /// How often work has come back by itself for what was left open, since somebody last asked for any.
    returns: usize,
    /// Counts the appointments, so that only the latest is kept.
    appointment: usize,
    /// True until the latest appointment has come.
    expected: bool,
}

/// How long to wait before saving, and then before each further try.
const TRIES: [Duration; 5] = match cfg!(test) {
    true => [Duration::from_millis(50); 5],
    false => [
        Duration::from_millis(800),
        Duration::from_secs(2),
        Duration::from_secs(5),
        Duration::from_secs(15),
        Duration::from_secs(60),
    ],
};

/// How long to wait before asking again for what a busy server left open. After that it is up to the next start.
const PAUSES: [Duration; 3] = match cfg!(test) {
    true => [Duration::from_millis(30); 3],
    false => [Duration::from_secs(30), Duration::from_secs(120), Duration::from_secs(300)],
};

/// Takes what the core process says, as JSON.
pub type Listener = Arc<dyn Fn(String) + Send + Sync>;

/// Tells the listener that no work is left.
pub const IDLE: &str = r#"{"on":"idle"}"#;

/// The process that scans, talks to Steam and fetches metadata. It runs only while there is work.
#[derive(Clone)]
pub struct Core {
    program: PathBuf,
    data: Arc<Data>,
    listener: Listener,
    line: Arc<Mutex<Line>>,
}

impl Core {
    pub fn new(program: PathBuf, data: Arc<Data>, listener: Listener) -> Self {
        Self { program, data, listener, line: Arc::default() }
    }

    pub fn send(&self, command: &Value) {
        let mut line = self.line.lock().unwrap();
        if line.stopped {
            return;
        }
        if !matches!(command["do"].as_str(), Some("catch-up" | "installs" | "patch")) {
            line.returns = 0;
        }
        let text = format!("{command}\n");
        if let Some(input) = &mut line.input
            && input.write_all(text.as_bytes()).and_then(|()| input.flush()).is_ok()
        {
            return;
        }
        line.waiting.push(text);
        if !std::mem::replace(&mut line.active, true) {
            let core = self.clone();
            std::thread::spawn(move || core.run());
        }
    }

    /// Passes a change on to work that is already running; the next start reads it from disk.
    pub fn inform(&self, command: &Value) {
        if self.line.lock().unwrap().active {
            self.send(command);
        }
    }

    /// Sends the command later, when no process has to stay in memory for it and no game fills the screen.
    fn return_later(&self, line: &mut Line, command: Value) {
        let Some(&pause) = PAUSES.get(line.returns) else { return };
        line.returns += 1;
        line.appointment += 1;
        line.expected = true;
        let (core, appointment) = (self.clone(), line.appointment);
        std::thread::spawn(move || {
            std::thread::sleep(pause);
            while calm::is_screen_taken() {
                std::thread::sleep(Duration::from_secs(10));
            }
            let mut line = core.line.lock().unwrap();
            if line.appointment == appointment {
                line.expected = false;
                drop(line);
                core.send(&command);
            }
        });
    }

    /// True when the work is only interrupted, because a server was too busy for all of it.
    pub fn comes_back(&self) -> bool {
        self.line.lock().unwrap().expected
    }

    /// Ends all work. Once this returns, nothing that the process still says changes the data.
    pub fn stop(&self) {
        let mut line = self.line.lock().unwrap();
        line.stopped = true;
        line.input = None;
        line.returned.clear();
        line.waiting.clear();
        line.appointment += 1;
        line.expected = false;
    }

    /// Ends all work and waits until its process has let go of every file.
    pub fn end(&self) {
        self.stop();
        for step in 0..500 {
            let mut line = self.line.lock().unwrap();
            if !line.active {
                return;
            }
            if step == 150
                && let Some(process) = &mut line.process
            {
                let _ = process.kill();
            }
            drop(line);
            std::thread::sleep(Duration::from_millis(20));
        }
    }

    /// Takes work again after an end.
    pub fn resume(&self) {
        self.line.lock().unwrap().stopped = false;
        (self.listener)(IDLE.into());
    }

    fn run(&self) {
        loop {
            let result = self.work();
            let mut line = self.line.lock().unwrap();
            line.input = None;
            if let Err(error) = result {
                shell::report("core", error);
                line.returned.clear();
                line.waiting.clear();
            }
            if line.returned.is_empty() && line.waiting.is_empty() {
                line.active = false;
                if !line.stopped {
                    (self.listener)(IDLE.into());
                }
                return;
            }
        }
    }

    fn work(&self) -> std::io::Result<()> {
        self.data.save();
        let mut process = Command::new(&self.program)
            .arg("--data-dir")
            .arg(&self.data.folder)
            // Collects garbage after every 4 MB (hexadecimal) instead of after the size of the processor's cache.
            .env("DOTNET_GCgen0size", "400000")
            .env("DOTNET_GCgen0MaxBudget", "400000")
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped())
            .creation_flags(CREATE_NO_WINDOW.0 | BELOW_NORMAL_PRIORITY_CLASS.0)
            .spawn()?;
        let (output, errors) = (process.stdout.take().unwrap(), process.stderr.take().unwrap());
        {
            let line = &mut *self.line.lock().unwrap();
            // Without its input the process ends by itself.
            let mut input = process.stdin.take().unwrap();
            line.process = Some(process);
            if !line.stopped {
                for command in line.returned.drain(..).chain(line.waiting.drain(..)) {
                    input.write_all(command.as_bytes())?;
                }
                input.flush()?;
                line.input = Some(Box::new(input));
            }
        }
        for event in BufReader::new(output).lines() {
            self.receive(&event?);
        }
        let mut last_words = String::new();
        let _ = errors.take(16_384).read_to_string(&mut last_words);
        let process = self.line.lock().unwrap().process.take();
        let status = process.unwrap().wait()?;
        if !status.success() {
            shell::report("core", format!("{status}\n{}", last_words.trim()));
        }
        Ok(())
    }

    fn receive(&self, event: &str) {
        let Ok(Value::Object(mut message)) = serde_json::from_str::<Value>(event) else { return };
        let mut line = self.line.lock().unwrap();
        if line.stopped {
            return;
        }
        let id = message.get("id").and_then(Value::as_str).unwrap_or_default().to_owned();
        match message.get("on").and_then(Value::as_str).unwrap_or_default() {
            "game" => {
                let Some(Value::Object(set)) = message.get("set") else { return };
                self.data.library.lock().unwrap().change(&id, set);
                let set = listed(set);
                self.data.save_soon();
                message.insert("set".into(), Value::Object(set));
                (self.listener)(Value::Object(message).to_string());
            }
            "gone" => {
                self.data.library.lock().unwrap().remove(&id);
                self.data.save_soon();
                (self.listener)(event.to_owned());
            }
            "settings" => {
                if let Some(Value::Object(set)) = message.get("set") {
                    self.data.settings.lock().unwrap().change(set);
                    self.data.save_soon();
                }
                (self.listener)(event.to_owned());
            }
            "fault" => shell::report("core", event),
            "again" => line.returned.extend(message.get("command").map(|command| format!("{command}\n"))),
            "rest" => {
                // From here on new commands wait for the next process.
                let input = line.input.take();
                if let Some(later) = message.remove("later") {
                    self.return_later(&mut line, later);
                }
                drop(line);
                self.data.save();
                if let Some(mut input) = input {
                    let _ = input.write_all(b"{\"do\":\"saved\"}\n");
                }
            }
            _ => (self.listener)(event.to_owned()),
        }
    }
}

#[cfg(test)]
mod tests {
    use std::fs::OpenOptions;
    use std::os::windows::fs::OpenOptionsExt;
    use std::path::Path;
    use std::time::Instant;

    use serde_json::json;

    use super::*;
    use crate::file::test_folder;

    /// A core whose process is only pretended: what it is told and what the app hears end up in two lists.
    fn pretend(name: &str) -> (Core, Arc<Mutex<Vec<u8>>>, Arc<Mutex<Vec<String>>>) {
        struct Told(Arc<Mutex<Vec<u8>>>);
        impl Write for Told {
            fn write(&mut self, text: &[u8]) -> std::io::Result<usize> {
                self.0.lock().unwrap().write(text)
            }
            fn flush(&mut self) -> std::io::Result<()> {
                Ok(())
            }
        }
        let folder = test_folder(name);
        let library = Library::open(&folder.join("library.json")).0;
        let settings = Settings::open(&folder.join("settings.json"));
        let (told, heard) = (Arc::new(Mutex::default()), Arc::new(Mutex::new(Vec::new())));
        let list = heard.clone();
        let listener = Arc::new(move |message| list.lock().unwrap().push(message));
        let core = Core::new(folder.join("no-such-program.exe"), Data::new(folder, library, settings), listener);
        let line = Line { input: Some(Box::new(Told(told.clone()))), active: true, ..Line::default() };
        *core.line.lock().unwrap() = line;
        (core, told, heard)
    }

    fn game(id: &str) -> String {
        json!({ "on": "game", "id": id, "set": { "Id": id, "Name": "Portal" } }).to_string()
    }

    fn stored(folder: &Path) -> String {
        std::fs::read_to_string(folder.join("library.json")).unwrap_or_default()
    }

    #[test]
    fn a_command_that_meets_a_resting_process_goes_to_the_next_one() {
        let (core, told, _) = pretend("rest");
        core.receive(&game("a"));
        core.send(&json!({ "do": "add" }));
        core.receive(r#"{"on":"rest"}"#);
        assert!(stored(&core.data.folder).contains("Portal"));
        core.send(&json!({ "do": "scan" }));
        core.receive(r#"{"on":"again","command":{"do":"add"}}"#);

        assert_eq!(told.lock().unwrap().as_slice(), b"{\"do\":\"add\"}\n{\"do\":\"saved\"}\n");
        let line = core.line.lock().unwrap();
        assert_eq!((&line.returned[..], &line.waiting[..]), (&["{\"do\":\"add\"}\n".to_owned()][..], &["{\"do\":\"scan\"}\n".to_owned()][..]));
    }

    #[test]
    fn what_a_busy_server_left_open_is_asked_for_again_a_few_times() {
        let (core, ..) = pretend("later");
        let rest = r#"{"on":"rest","later":{"do":"catch-up","scan":true}}"#;
        let came_back = || {
            std::thread::sleep(Duration::from_millis(200));
            std::mem::take(&mut core.line.lock().unwrap().waiting).len()
        };
        assert!(!core.comes_back());
        core.receive(rest);
        core.receive(rest);
        assert!(core.comes_back());
        assert_eq!(came_back(), 1);
        assert!(!core.comes_back());
        core.receive(rest);
        assert_eq!(came_back(), 1);
        core.receive(rest);
        assert_eq!(came_back(), 0);

        core.send(&json!({ "do": "scan" }));
        core.receive(rest);
        assert_eq!(came_back(), 2);

        core.receive(rest);
        core.stop();
        core.resume();
        assert!(!core.comes_back());
        assert_eq!(came_back(), 0);
    }

    #[test]
    fn us_073_after_a_reset_nothing_is_left_in_memory_or_written_back() {
        let (core, ..) = pretend("over");
        let data = &core.data;
        core.receive(&game("a"));
        data.settings.lock().unwrap().change(serde_json::from_value::<serde_json::Map<_, _>>(json!({ "Theme": "Codec" })).as_ref().unwrap());
        data.save();
        let erase = || ["library.json", "settings.json"].iter().try_for_each(|name| std::fs::remove_file(data.folder.join(name)));

        data.start_over(erase).unwrap();
        data.save();

        assert!(data.library.lock().unwrap().game("a").is_none());
        assert!(data.settings.lock().unwrap().values().is_empty());
        assert!(!data.folder.join("library.json").exists() && !data.folder.join("settings.json").exists());
    }

    #[test]
    fn nothing_changes_the_data_after_a_stop() {
        let (core, told, heard) = pretend("stop");
        core.receive(&game("a"));
        core.stop();
        core.data.save();
        let (before, heard_before) = (stored(&core.data.folder), heard.lock().unwrap().len());

        core.receive(&game("b"));
        core.receive(r#"{"on":"settings","set":{"SteamAccountName":"late"}}"#);
        core.receive(r#"{"on":"rest"}"#);
        core.send(&json!({ "do": "scan" }));
        std::thread::sleep(Duration::from_millis(1000));

        assert_eq!(stored(&core.data.folder), before);
        assert!(core.data.settings.lock().unwrap().text("SteamAccountName").is_none());
        assert!(told.lock().unwrap().is_empty());
        assert_eq!(heard.lock().unwrap().len(), heard_before);
    }

    #[test]
    fn a_click_does_not_wait_for_a_file_in_use_and_nothing_is_lost() {
        let (core, ..) = pretend("disk");
        let data = &core.data;
        let settings = |set: Value| data.settings.lock().unwrap().change(set.as_object().unwrap());
        core.receive(&game("a"));
        settings(json!({ "Theme": "Classic" }));
        data.save();

        let held = ["library.json", "settings.json"]
            .map(|name| OpenOptions::new().read(true).share_mode(0).open(data.folder.join(name)).unwrap());
        settings(json!({ "OnboardingCompleted": true }));
        data.save_soon();
        std::thread::sleep(Duration::from_millis(200));
        let begin = Instant::now();
        settings(json!({ "ScanOnStartup": true }));
        core.receive(&game("b"));
        core.send(&json!({ "do": "scan" }));
        assert!(begin.elapsed() < Duration::from_millis(50), "{:?}", begin.elapsed());

        std::thread::sleep(Duration::from_millis(600));
        drop(held);
        let is_saved = || {
            let kept = Settings::open(&data.folder.join("settings.json"));
            kept.is("OnboardingCompleted") && kept.is("ScanOnStartup") && stored(&data.folder).contains("\"b\"")
        };
        assert!((0..30).any(|_| {
            std::thread::sleep(Duration::from_millis(100));
            is_saved()
        }));
    }

    #[test]
    fn us_073_an_end_waits_until_the_work_is_over() {
        let (core, ..) = pretend("end");
        let other = core.clone();
        let work = std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(150));
            other.line.lock().unwrap().active = false;
        });
        core.end();
        assert!(!core.line.lock().unwrap().active);
        work.join().unwrap();
    }

    #[test]
    fn a_core_that_cannot_start_says_so() {
        let (core, _, heard) = pretend("missing");
        *core.line.lock().unwrap() = Line::default();
        core.send(&json!({ "do": "scan" }));
        for _ in 0..100 {
            if !core.line.lock().unwrap().active {
                break;
            }
            std::thread::sleep(Duration::from_millis(20));
        }
        assert_eq!(*heard.lock().unwrap(), [IDLE]);
    }
}
