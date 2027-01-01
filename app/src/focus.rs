use std::path::Path;
use std::sync::Mutex;
use std::time::{Duration, Instant};

use windows::Win32::Foundation::{CloseHandle, HWND, LPARAM, WPARAM};
use windows::Win32::System::Threading::{
    AttachThreadInput, GetCurrentThreadId, OpenProcess, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION, QueryFullProcessImageNameW,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GW_OWNER, GetForegroundWindow, GetWindow, GetWindowTextW, GetWindowThreadProcessId, IsIconic, IsWindowVisible, MSG,
    PM_NOREMOVE, PeekMessageW, PostMessageW, SetForegroundWindow, WM_CLOSE,
};
use windows::core::{BOOL, PWSTR};

use crate::install::{Install, Launcher};

/// How long the player may take in the launcher's dialog.
const PATIENCE: Duration = Duration::from_secs(10 * 60);

struct Asked {
    launcher: Launcher,
    game: String,
    at: Instant,
    sundown: isize,
}

/// Brings Sundown back to the front and closes the launcher's window once the player has answered the dialog in which it asks where to install a game.
#[derive(Default)]
pub struct Return(Mutex<Option<Asked>>);

impl Return {
    pub fn expect(&self, (launcher, game): (Launcher, String), sundown: isize) {
        *self.0.lock().unwrap() = Some(Asked { launcher, game, at: Instant::now(), sundown });
    }

    /// A launcher installs these games now.
    pub fn started(&self, games: &[Install]) {
        if let Some(asked) = self.take(games, Instant::now()) {
            come_back(&asked);
        }
    }

    fn take(&self, games: &[Install], now: Instant) -> Option<Asked> {
        let mut asked = self.0.lock().unwrap();
        asked.take_if(|asked| games.iter().any(|game| game.launcher == asked.launcher && game.id == asked.game)).filter(|asked| now - asked.at < PATIENCE)
    }
}

/// Leaves everything as it is when the player has gone on to something else or has put Sundown away.
fn come_back(asked: &Asked) {
    let sundown = HWND(asked.sundown as _);
    unsafe {
        let front = GetForegroundWindow();
        if !is_open(sundown) || (front != sundown && !belongs_to(front, asked.launcher)) {
            return;
        }
        if front != sundown {
            take_front(front, sundown);
        }
        // Like its X: the launcher goes on in the notification area. If Sundown did not get the front, it does now.
        if let Some(window) = main_window(asked.launcher) {
            let _ = PostMessageW(Some(window), WM_CLOSE, WPARAM(0), LPARAM(0));
        }
    }
}

/// Windows lets only the thread that has the front give it away, so this one joins it for a moment.
unsafe fn take_front(from: HWND, to: HWND) {
    unsafe {
        // Gives this thread the message queue it needs for that.
        let _ = PeekMessageW(&mut MSG::default(), None, 0, 0, PM_NOREMOVE);
        let (this, other) = (GetCurrentThreadId(), GetWindowThreadProcessId(from, None));
        let is_joined = AttachThreadInput(this, other, true).as_bool();
        let _ = SetForegroundWindow(to);
        if is_joined {
            let _ = AttachThreadInput(this, other, false);
        }
    }
}

fn is_open(window: HWND) -> bool {
    unsafe { IsWindowVisible(window).as_bool() && !IsIconic(window).as_bool() }
}

fn belongs_to(window: HWND, launcher: Launcher) -> bool {
    let mut path = [0; 1024];
    let mut length = path.len() as u32;
    unsafe {
        let mut process = 0;
        GetWindowThreadProcessId(window, Some(&mut process));
        let Ok(handle) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process) else { return false };
        let read = QueryFullProcessImageNameW(handle, PROCESS_NAME_WIN32, PWSTR(path.as_mut_ptr()), &mut length);
        let _ = CloseHandle(handle);
        read.is_ok() && is_program_of(launcher, Path::new(&String::from_utf16_lossy(&path[..length as usize])))
    }
}

fn is_program_of(launcher: Launcher, path: &Path) -> bool {
    path.file_name().is_some_and(|name| launcher.programs().iter().any(|program| name.eq_ignore_ascii_case(program)))
}

/// The launcher's window with the store and the library, also while it is minimized. None while it is only in the tray.
fn main_window(launcher: Launcher) -> Option<HWND> {
    struct Search {
        launcher: Launcher,
        title: &'static str,
        found: Option<HWND>,
    }
    unsafe extern "system" fn look(window: HWND, search: LPARAM) -> BOOL {
        let search = unsafe { &mut *(search.0 as *mut Search) };
        let mut title = [0; 64];
        let is_it = unsafe {
            let length = GetWindowTextW(window, &mut title) as usize;
            String::from_utf16_lossy(&title[..length]) == search.title
                && IsWindowVisible(window).as_bool()
                && GetWindow(window, GW_OWNER).is_err()
                && belongs_to(window, search.launcher)
        };
        if is_it {
            search.found = Some(window);
        }
        BOOL(!is_it as i32)
    }
    let mut search = Search { launcher, title: launcher.window()?, found: None };
    let _ = unsafe { EnumWindows(Some(look), LPARAM(&mut search as *mut _ as isize)) };
    search.found
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn us_041_sundown_returns_once_and_only_for_the_game_it_asked_for() {
        let game = |launcher, id: &str| Install { launcher, id: id.into(), done: 0, total: 0, share: 0.0, speed: 0 };
        let back = Return::default();
        let ask = || back.expect((Launcher::Steam, "620".into()), 0);
        let portal = [game(Launcher::Steam, "400"), game(Launcher::Steam, "620")];
        let now = Instant::now();
        assert!(back.take(&portal, now).is_none());
        ask();
        assert!(back.take(&portal[..1], now).is_none());
        assert!(back.take(&[game(Launcher::Epic, "620")], now).is_none());
        assert!(back.take(&portal, now).is_some());
        assert!(back.take(&portal, now).is_none());
        ask();
        assert!(back.take(&portal, Instant::now() + PATIENCE).is_none());
    }

    #[test]
    fn only_the_programs_of_the_launcher_give_way() {
        let steam = |path: &str| is_program_of(Launcher::Steam, Path::new(path));
        assert!(steam("C:\\Steam\\bin\\cef\\cef.win64\\steamwebhelper.exe"));
        assert!(steam("C:\\Steam\\Steam.exe"));
        assert!(!steam("C:\\Steam\\steamapps\\common\\Portal 2\\portal2.exe"));
        assert!(!steam("C:\\Epic\\EpicGamesLauncher.exe"));
    }
}
