use std::fmt::Display;
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::{Mutex, OnceLock};

use windows::Win32::System::SystemInformation::GetLocalTime;

const LARGEST: u64 = 1 << 20;

static FILE: OnceLock<PathBuf> = OnceLock::new();
static LAST: Mutex<String> = Mutex::new(String::new());

/// Problems and crashes are written to this file from here on. An installed app has no console to show them.
pub fn report_to(file: PathBuf) {
    let _ = FILE.set(file);
    std::panic::set_hook(Box::new(|crash| report("crash", crash)));
}

/// Something that goes wrong in every frame is written once.
pub fn report(source: &str, problem: impl Display) {
    let problem = format!("[{source}] {problem}");
    eprintln!("{problem}");
    let Some(file) = FILE.get() else { return };
    let mut last = LAST.lock().unwrap_or_else(|broken| broken.into_inner());
    if *last == problem {
        return;
    }
    if file.metadata().is_ok_and(|about| about.len() > LARGEST) {
        let _ = fs::remove_file(file);
    }
    let now = unsafe { GetLocalTime() };
    let time = format!("{:04}-{:02}-{:02} {:02}:{:02}:{:02}", now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond);
    let _ = file.parent().map(fs::create_dir_all);
    let _ = OpenOptions::new()
        .create(true)
        .append(true)
        .open(file)
        .and_then(|mut file| file.write_all(format!("{time} {problem}\n").as_bytes()));
    *last = problem;
}
