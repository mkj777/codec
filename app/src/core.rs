use std::io::{BufRead, BufReader, Read, Write};
use std::os::windows::process::CommandExt;
use std::path::PathBuf;
use std::process::{ChildStdin, Command, Stdio};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use serde_json::{Value, json};
use windows::Win32::System::Threading::{BELOW_NORMAL_PRIORITY_CLASS, CREATE_NO_WINDOW};

use crate::library::{Library, listed};
use crate::settings::Settings;

/// Everything on disk that the interface and the core process both change.
pub struct Data {
    pub folder: PathBuf,
    pub library: Mutex<Library>,
    pub settings: Mutex<Settings>,
    saving: Mutex<bool>,
}

impl Data {
    pub fn new(folder: PathBuf, library: Library, settings: Settings) -> Arc<Self> {
        Arc::new(Self { folder, library: Mutex::new(library), settings: Mutex::new(settings), saving: Mutex::new(false) })
    }

    pub fn save(&self) {
        if let Err(error) = self.library.lock().unwrap().save() {
            shell::report("library", error);
        }
    }

    /// Saves what comes within the next moment in one go, off the calling thread.
    pub fn save_soon(self: &Arc<Self>) {
        if std::mem::replace(&mut *self.saving.lock().unwrap(), true) {
            return;
        }
        let data = self.clone();
        std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(800));
            *data.saving.lock().unwrap() = false;
            data.save();
        });
    }
}

#[derive(Default)]
struct Line {
    input: Option<ChildStdin>,
    waiting: Vec<String>,
    active: bool,
}

/// Takes what the core process says, as JSON.
pub type Listener = Arc<dyn Fn(String) + Send + Sync>;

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
        let text = format!("{command}\n");
        if let Some(input) = &mut line.input {
            if input.write_all(text.as_bytes()).and_then(|()| input.flush()).is_ok() {
                return;
            }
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

    pub fn stop(&self) {
        let mut line = self.line.lock().unwrap();
        line.waiting.clear();
        line.input = None;
    }

    fn run(&self) {
        loop {
            if let Err(error) = self.work() {
                shell::report("core", error);
                self.line.lock().unwrap().waiting.clear();
            }
            let mut line = self.line.lock().unwrap();
            line.input = None;
            if line.waiting.is_empty() {
                line.active = false;
                break;
            }
        }
        (self.listener)(json!({ "on": "idle" }).to_string());
    }

    fn work(&self) -> std::io::Result<()> {
        self.data.save();
        let mut child = Command::new(&self.program)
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
        let mut input = child.stdin.take().unwrap();
        {
            let mut line = self.line.lock().unwrap();
            for command in line.waiting.drain(..) {
                input.write_all(command.as_bytes())?;
            }
            input.flush()?;
            line.input = Some(input);
        }
        for event in BufReader::new(child.stdout.take().unwrap()).lines() {
            self.receive(&event?);
        }
        let mut last_words = String::new();
        let _ = child.stderr.take().unwrap().take(16_384).read_to_string(&mut last_words);
        let status = child.wait()?;
        if !status.success() {
            shell::report("core", format!("{status}\n{}", last_words.trim()));
        }
        Ok(())
    }

    fn receive(&self, event: &str) {
        let Ok(Value::Object(mut message)) = serde_json::from_str::<Value>(event) else { return };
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
                }
                (self.listener)(event.to_owned());
            }
            "fault" => shell::report("core", event),
            "rest" => {
                self.data.save();
                // From here on new commands wait for the next process.
                if let Some(mut input) = self.line.lock().unwrap().input.take() {
                    let _ = input.write_all(b"{\"do\":\"saved\"}\n");
                }
            }
            _ => (self.listener)(event.to_owned()),
        }
    }
}
