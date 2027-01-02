use std::path::Path;
use std::sync::Mutex;
use std::time::{Duration, Instant};

use serde_json::Value;
use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
use windows::Win32::System::Threading::{AttachThreadInput, GetCurrentThreadId};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GW_OWNER, GetClassNameW, GetForegroundWindow, GetWindow, GetWindowTextW, GetWindowThreadProcessId, IsIconic,
    IsWindowVisible, MSG, PM_NOREMOVE, PeekMessageW, PostMessageW, SHOW_WINDOW_CMD, SW_MINIMIZE, SW_SHOWMINNOACTIVE, SetForegroundWindow,
    ShowWindowAsync, WM_CLOSE,
};
use windows::core::BOOL;

use crate::install::{Install, Launcher};
use crate::programs;

/// How long the player may take in the launcher's dialog.
const PATIENCE: Duration = Duration::from_secs(10 * 60);

/// What the launcher was asked to do with a game.
#[derive(Clone, Copy, PartialEq)]
pub enum Wish {
    Install,
    Uninstall,
}

struct Asked {
    wish: Wish,
    launcher: Launcher,
    /// The id the game has at its launcher.
    game: String,
    /// The id it has in the library.
    entry: String,
    at: Instant,
    sundown: isize,
}

/// Brings Sundown back to the front and puts the launcher's window away once the launcher does what Sundown asked it for:
/// it has begun to install the game, or the game is gone.
#[derive(Default)]
pub struct Return(Mutex<Option<Asked>>);

impl Return {
    pub fn expect(&self, wish: Wish, (launcher, game): (Launcher, String), entry: &str, sundown: isize) {
        *self.0.lock().unwrap() = Some(Asked { wish, launcher, game, entry: entry.to_owned(), at: Instant::now(), sundown });
    }

    /// A launcher installs these games now.
    pub fn started(&self, games: &[Install]) {
        let is_it = |asked: &Asked| asked.wish == Wish::Install && games.iter().any(|game| game.launcher == asked.launcher && game.id == asked.game);
        if let Some(asked) = self.take(is_it, Instant::now()) {
            come_back(&asked);
        }
    }

    /// The core says something about a game. A small one may be installed before anyone saw it on its way.
    pub fn heard(&self, message: &str) {
        if let Some(asked) = self.take(|asked| is_fulfilled(asked, message), Instant::now()) {
            std::thread::spawn(move || come_back(&asked));
        }
    }

    fn take(&self, is_it: impl Fn(&Asked) -> bool, now: Instant) -> Option<Asked> {
        let mut asked = self.0.lock().unwrap();
        asked.take_if(|asked| is_it(asked)).filter(|asked| now - asked.at < PATIENCE)
    }
}

fn is_fulfilled(asked: &Asked, message: &str) -> bool {
    if !message.contains("IsInstalled") {
        return false;
    }
    let Ok(message) = serde_json::from_str::<Value>(message) else { return false };
    message["on"] == "game" && message["id"] == asked.entry && message["set"]["IsInstalled"] == (asked.wish == Wish::Install)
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
        // The launcher goes on without its window. If Sundown did not get the front, it does now.
        leave(asked.launcher, SW_MINIMIZE);
    }
}

/// Closes the launcher's window, or minimizes it where the launcher might end with it. False while it has none.
fn leave(launcher: Launcher, minimize: SHOW_WINDOW_CMD) -> bool {
    let Some(window) = main_window(launcher) else { return false };
    unsafe {
        if launcher.rests_when_closed() {
            let _ = PostMessageW(Some(window), WM_CLOSE, WPARAM(0), LPARAM(0));
        } else {
            let _ = ShowWindowAsync(window, minimize);
        }
    }
    true
}

/// Puts the launcher's window away while something else, such as a game, has the front and keeps it. False while it has none.
pub fn put_away(launcher: Launcher) -> bool {
    leave(launcher, SW_SHOWMINNOACTIVE)
}

pub fn is_shown(launcher: Launcher) -> bool {
    main_window(launcher).is_some()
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
    let mut process = 0;
    unsafe { GetWindowThreadProcessId(window, Some(&mut process)) };
    programs::path_of(process).is_some_and(|path| is_program_of(launcher, &path))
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
        let mut class = [0; 64];
        let is_it = unsafe {
            let length = GetWindowTextW(window, &mut title) as usize;
            String::from_utf16_lossy(&title[..length]) == search.title
                && IsWindowVisible(window).as_bool()
                && GetWindow(window, GW_OWNER).is_err()
                && search.launcher.class().is_none_or(|wanted| {
                    let length = GetClassNameW(window, &mut class) as usize;
                    String::from_utf16_lossy(&class[..length]) == wanted
                })
                && belongs_to(window, search.launcher)
        };
        if is_it {
            search.found = Some(window);
        }
        BOOL(!is_it as i32)
    }
    let mut search = Search { launcher, title: launcher.window(), found: None };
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
        let ask = |wish| back.expect(wish, (Launcher::Steam, "620".into()), "portal", 0);
        let is_waiting = || back.0.lock().unwrap().is_some();
        let portal = [game(Launcher::Steam, "400"), game(Launcher::Steam, "620")];
        ask(Wish::Install);
        back.started(&portal[..1]);
        back.started(&[game(Launcher::Epic, "620")]);
        assert!(is_waiting());
        back.started(&portal);
        assert!(!is_waiting());
        ask(Wish::Uninstall);
        back.started(&portal);
        assert!(is_waiting());
        assert!(back.take(|_| true, Instant::now() + PATIENCE).is_none());
    }

    #[test]
    fn us_041a_sundown_returns_once_the_game_is_gone() {
        let back = Return::default();
        let says = |id: &str, installed: bool| serde_json::json!({ "on": "game", "id": id, "set": { "IsInstalled": installed } }).to_string();
        for (wish, other, done) in [(Wish::Uninstall, true, false), (Wish::Install, false, true)] {
            back.expect(wish, (Launcher::Epic, "Otter".into()), "otter", 0);
            for message in [says("heron", done), says("otter", other), r#"{"on":"game","id":"otter","set":{"FolderSize":0}}"#.into()] {
                back.heard(&message);
                assert!(back.0.lock().unwrap().is_some());
            }
            back.heard(&says("otter", done));
            assert!(back.0.lock().unwrap().is_none());
        }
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
