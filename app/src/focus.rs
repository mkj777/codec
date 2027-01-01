use std::path::Path;
use std::sync::Mutex;
use std::time::{Duration, Instant};

use windows::Win32::Foundation::{CloseHandle, HWND, LPARAM};
use windows::Win32::System::Threading::{
    AttachThreadInput, GetCurrentThreadId, OpenProcess, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION, QueryFullProcessImageNameW,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GW_OWNER, GetForegroundWindow, GetWindow, GetWindowTextW, GetWindowThreadProcessId, IsIconic, IsWindowVisible, MSG,
    PM_NOREMOVE, PeekMessageW, SW_MINIMIZE, SW_SHOWMINNOACTIVE, SetForegroundWindow, ShowWindowAsync,
};
use windows::core::{BOOL, PWSTR};

/// How long the player may take in Steam's dialog.
const PATIENCE: Duration = Duration::from_secs(10 * 60);

struct Asked {
    game: u32,
    at: Instant,
    sundown: isize,
    was_steam_open: bool,
}

/// Brings Sundown back to the front once the player has answered the dialog in which Steam asks where to install a game.
#[derive(Default)]
pub struct Return(Mutex<Option<Asked>>);

impl Return {
    /// Belongs before the request, because Steam opens its window for it.
    pub fn expect(&self, game: u32, sundown: isize) {
        *self.0.lock().unwrap() = Some(Asked { game, at: Instant::now(), sundown, was_steam_open: main_window().is_some_and(is_open) });
    }

    /// Steam installs these games now.
    pub fn started(&self, games: impl IntoIterator<Item = u32>) {
        if let Some(asked) = self.take(games, Instant::now()) {
            come_back(&asked);
        }
    }

    fn take(&self, games: impl IntoIterator<Item = u32>, now: Instant) -> Option<Asked> {
        let mut asked = self.0.lock().unwrap();
        let game = asked.as_ref()?.game;
        if !games.into_iter().any(|id| id == game) {
            return None;
        }
        asked.take().filter(|asked| now - asked.at < PATIENCE)
    }
}

/// Leaves everything as it is when the player has gone on to something else or has put Sundown away.
fn come_back(asked: &Asked) {
    let sundown = HWND(asked.sundown as _);
    unsafe {
        let front = GetForegroundWindow();
        if !is_open(sundown) || (front != sundown && !is_steam(front)) {
            return;
        }
        let is_front = front == sundown || take_front(front, sundown);
        if !asked.was_steam_open && let Some(steam) = main_window().filter(|window| is_open(*window)) {
            // Minimizing the window in front hands the front to the one behind it, which is Sundown.
            let _ = ShowWindowAsync(steam, if is_front { SW_SHOWMINNOACTIVE } else { SW_MINIMIZE });
        }
    }
}

/// Windows lets only the thread that has the front give it away, so this one joins it for a moment.
unsafe fn take_front(from: HWND, to: HWND) -> bool {
    unsafe {
        // Gives this thread the message queue it needs for that.
        let _ = PeekMessageW(&mut MSG::default(), None, 0, 0, PM_NOREMOVE);
        let (this, other) = (GetCurrentThreadId(), GetWindowThreadProcessId(from, None));
        let is_joined = AttachThreadInput(this, other, true).as_bool();
        let _ = SetForegroundWindow(to);
        if is_joined {
            let _ = AttachThreadInput(this, other, false);
        }
        GetForegroundWindow() == to
    }
}

fn is_open(window: HWND) -> bool {
    unsafe { IsWindowVisible(window).as_bool() && !IsIconic(window).as_bool() }
}

/// Steam draws its windows in a process of its own.
fn is_steam(window: HWND) -> bool {
    let mut path = [0; 1024];
    let mut length = path.len() as u32;
    unsafe {
        let mut process = 0;
        GetWindowThreadProcessId(window, Some(&mut process));
        let Ok(handle) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process) else { return false };
        let read = QueryFullProcessImageNameW(handle, PROCESS_NAME_WIN32, PWSTR(path.as_mut_ptr()), &mut length);
        let _ = CloseHandle(handle);
        read.is_ok() && is_steam_program(Path::new(&String::from_utf16_lossy(&path[..length as usize])))
    }
}

fn is_steam_program(path: &Path) -> bool {
    path.file_name().is_some_and(|name| ["steam.exe", "steamwebhelper.exe"].iter().any(|steam| name.eq_ignore_ascii_case(steam)))
}

/// Steam's window with the store and the library, also while it is minimized. None while it is only in the tray.
fn main_window() -> Option<HWND> {
    unsafe extern "system" fn look(window: HWND, found: LPARAM) -> BOOL {
        let mut title = [0; 8];
        let is_it = unsafe {
            let length = GetWindowTextW(window, &mut title) as usize;
            String::from_utf16_lossy(&title[..length]) == "Steam"
                && IsWindowVisible(window).as_bool()
                && GetWindow(window, GW_OWNER).is_err()
                && is_steam(window)
        };
        if is_it {
            unsafe { *(found.0 as *mut Option<HWND>) = Some(window) };
        }
        BOOL(!is_it as i32)
    }
    let mut found = None;
    let _ = unsafe { EnumWindows(Some(look), LPARAM(&mut found as *mut _ as isize)) };
    found
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn us_041_sundown_returns_once_and_only_for_the_game_it_asked_for() {
        let back = Return::default();
        let ask = |game| *back.0.lock().unwrap() = Some(Asked { game, at: Instant::now(), sundown: 0, was_steam_open: false });
        let now = Instant::now();
        assert!(back.take([620], now).is_none());
        ask(620);
        assert!(back.take([400], now).is_none());
        assert!(back.take([400, 620], now).is_some());
        assert!(back.take([620], now).is_none());
        ask(620);
        assert!(back.take([620], Instant::now() + PATIENCE).is_none());
    }

    #[test]
    fn only_the_programs_of_steam_give_way() {
        assert!(is_steam_program(Path::new("C:\\Steam\\bin\\cef\\cef.win64\\steamwebhelper.exe")));
        assert!(is_steam_program(Path::new("C:\\Steam\\Steam.exe")));
        assert!(!is_steam_program(Path::new("C:\\Steam\\steamapps\\common\\Portal 2\\portal2.exe")));
    }
}
