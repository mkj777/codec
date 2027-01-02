use std::ffi::OsStr;
use std::path::{Path, PathBuf};

use serde_json::{Value, json};
use windows::Win32::Foundation::{CloseHandle, HWND};
use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED, CoCreateInstance, CoInitializeEx, CoTaskMemFree};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_DWORD, RegGetValueW};
use windows::Win32::System::Threading::{OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION};
use windows::Win32::UI::Shell::Common::COMDLG_FILTERSPEC;
use windows::Win32::UI::Shell::{
    FileOpenDialog, IFileOpenDialog, IShellItem, SHCreateItemFromParsingName, SIGDN_FILESYSPATH, ShellExecuteW,
};
use windows::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;
use windows::core::{HSTRING, PCWSTR, w};

use crate::battlenet;
use crate::install::Launcher;
use crate::library::Fields;

/// How a launcher is asked for something: at an address, or by a program of its own and what that is told.
#[derive(Clone, Debug, PartialEq)]
pub enum Order {
    Address(String),
    Program { file: PathBuf, arguments: String },
}

/// What starting a game means for it right now.
#[derive(Debug, PartialEq)]
pub enum Target {
    Launcher { launcher: Launcher, order: Order, install: bool },
    File(PathBuf),
    Broken(PathBuf),
    None,
}

fn existing(path: Option<&str>) -> Option<PathBuf> {
    path.filter(|p| !p.trim().is_empty()).map(PathBuf::from).filter(|p| p.is_file())
}

fn escape(text: &str) -> String {
    text.bytes()
        .map(|b| if b.is_ascii_alphanumeric() || b"-_.~".contains(&b) { (b as char).to_string() } else { format!("%{b:02X}") })
        .collect()
}

/// The address at which Epic does something with a game. Its new launcher installs and uninstalls only by the full name;
/// starting works with the app id alone.
fn epic(game: &Fields, action: &str) -> Option<String> {
    let text = |name: &str| game.get(name).and_then(Value::as_str).filter(|text| !text.is_empty());
    let app = text("EpicAppId")?;
    let id = match (text("EpicNamespace"), text("EpicItemId")) {
        (Some(space), Some(item)) => format!("{space}:{item}:{app}"),
        _ if action == "launch" => app.to_owned(),
        _ => return None,
    };
    let silent = if action == "launch" { "&silent=true" } else { "" };
    Some(format!("com.epicgames.launcher://apps/{}?action={action}{silent}", escape(&id)))
}

pub fn target(game: &Fields) -> Target {
    let text = |name: &str| game.get(name).and_then(Value::as_str);
    let is = |name: &str| game.get(name).and_then(Value::as_bool).unwrap_or(false);
    let source = text("ImportedFrom").unwrap_or_default().to_lowercase();
    let steam = game.get("SteamID").and_then(Value::as_u64).filter(|_| source.starts_with("steam"));
    let is_epic = source.starts_with("epic");
    let is_battle_net = source == "battle.net";
    let riot = source == "riot games";
    let (installed, script, program) = (is("IsInstalled"), text("LaunchScript"), text("Executable"));
    let found = source.contains("heuristic");

    if let Some(id) = steam.filter(|_| (is("IsSteamOwned") || is("IsSteamFamily")) && !installed) {
        return Target::Launcher { launcher: Launcher::Steam, order: Order::Address(format!("steam://install/{id}")), install: true };
    }
    if is_epic && !installed && let Some(address) = epic(game, "install") {
        return Target::Launcher { launcher: Launcher::Epic, order: Order::Address(address), install: true };
    }
    if is_battle_net && !installed && let Some(order) = battlenet::order(game, battlenet::Wish::Install) {
        return Target::Launcher { launcher: Launcher::BattleNet, order, install: true };
    }
    let missing = || match [script, program].into_iter().flatten().find(|p| !p.trim().is_empty()) {
        Some(path) => Target::Broken(path.into()),
        None => Target::None,
    };
    if found && !installed {
        return missing();
    }
    let custom_script = is("UseLaunchScriptOverride") || !riot;
    if let Some(file) = existing(script.filter(|_| custom_script)) {
        return Target::File(file);
    }
    if let Some(file) = existing(program.filter(|_| is("UseExecutableOverride"))) {
        return Target::File(file);
    }
    if installed && let Some(id) = steam {
        return Target::Launcher { launcher: Launcher::Steam, order: Order::Address(format!("steam://rungameid/{id}")), install: false };
    }
    if installed && is_epic && let Some(address) = epic(game, "launch") {
        return Target::Launcher { launcher: Launcher::Epic, order: Order::Address(address), install: false };
    }
    if installed && is_battle_net && let Some(order) = battlenet::order(game, battlenet::Wish::Start) {
        return Target::Launcher { launcher: Launcher::BattleNet, order, install: false };
    }
    existing(script.filter(|_| riot)).or_else(|| existing(program)).map_or_else(missing, Target::File)
}

/// Who uninstalls a game, and how to ask for it. None for a game that is not here or whose source cannot be asked.
fn uninstaller(game: &Fields) -> Option<(Launcher, Order)> {
    let source = game.get("ImportedFrom").and_then(Value::as_str).unwrap_or_default().to_lowercase();
    let steam = game.get("SteamID").and_then(Value::as_u64).filter(|_| source.starts_with("steam"));
    game.get("IsInstalled").and_then(Value::as_bool).filter(|installed| *installed)?;
    if source.starts_with("epic") {
        return epic(game, "uninstall").map(|address| (Launcher::Epic, Order::Address(address)));
    }
    if source == "battle.net" {
        return battlenet::order(game, battlenet::Wish::Uninstall).map(|order| (Launcher::BattleNet, order));
    }
    steam.map(|id| (Launcher::Steam, Order::Address(format!("steam://uninstall/{id}"))))
}

/// The launcher that can uninstall a game.
pub fn uninstalls(game: &Fields) -> Option<&'static str> {
    uninstaller(game).map(|(launcher, _)| launcher.name())
}

/// Asks the launcher of a game to uninstall it and says what the player should be told.
pub fn uninstall(game: &Fields) -> Value {
    let name = game.get("Name").and_then(Value::as_str).unwrap_or_default();
    let asked = uninstaller(game).map(|(launcher, order)| (launcher.name(), give(&order)));
    match asked {
        Some((launcher, true)) => json!({ "title": format!("Confirm in {launcher}"), "detail": format!("It asks before it uninstalls {name}.") }),
        Some((launcher, false)) => json!({
            "failed": true,
            "title": format!("Couldn't ask {launcher} to uninstall {name}"),
            "detail": format!("Check that {launcher} is installed and signed in, then try again."),
        }),
        None => json!({ "failed": true, "title": format!("Couldn't uninstall {name}"), "detail": "It is no longer installed." }),
    }
}

/// The launcher that starting a game would ask to install it, and the id it has there. None in a test, which never reaches a launcher.
pub fn installs(game: &Fields) -> Option<(Launcher, String)> {
    let Target::Launcher { launcher, install: true, .. } = target(game) else { return None };
    known(game, launcher)
}

/// The launcher that uninstalling a game would ask, and the id it has there. None in a test.
pub fn leaves(game: &Fields) -> Option<(Launcher, String)> {
    known(game, uninstaller(game)?.0)
}

fn known(game: &Fields, launcher: Launcher) -> Option<(Launcher, String)> {
    let id = match launcher {
        Launcher::Steam => game.get("SteamID")?.as_u64()?.to_string(),
        Launcher::Epic => game.get("EpicAppId")?.as_str()?.to_owned(),
        Launcher::BattleNet => game.get("BattleNetUid")?.as_str()?.to_owned(),
    };
    (!is_test()).then_some((launcher, id))
}

/// How the play button should look.
pub fn state(game: &Fields) -> &'static str {
    match target(game) {
        Target::Launcher { install: true, .. } => "install",
        Target::Launcher { .. } | Target::File(_) => "play",
        Target::Broken(_) => "broken",
        Target::None => "none",
    }
}

fn is_test() -> bool {
    std::env::var_os("CODEC_SYNTHETIC_INPUT").is_some()
}

fn execute(what: &OsStr, arguments: Option<&str>, folder: Option<&Path>) -> bool {
    if is_test() {
        eprintln!("would open {} {}", what.display(), arguments.unwrap_or_default());
        return true;
    }
    let what = HSTRING::from(what);
    let arguments = arguments.map(HSTRING::from);
    let folder = folder.map(|f| HSTRING::from(f));
    let pointer = |text: &Option<HSTRING>| text.as_ref().map_or(PCWSTR::null(), |t| PCWSTR(t.as_ptr()));
    // Some of what Windows starts through needs COM on the calling thread.
    let _ = unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED) };
    let result = unsafe { ShellExecuteW(None, w!("open"), &what, pointer(&arguments), pointer(&folder), SW_SHOWNORMAL) };
    result.0 as isize > 32
}

fn give(order: &Order) -> bool {
    match order {
        Order::Address(address) => execute(OsStr::new(address), None, None),
        Order::Program { file, arguments } => execute(file.as_os_str(), Some(arguments), file.parent()),
    }
}

pub fn is_steam_running() -> bool {
    let mut process = 0u32;
    let mut size = 4u32;
    unsafe {
        let key = w!("Software\\Valve\\Steam\\ActiveProcess");
        let read = RegGetValueW(HKEY_CURRENT_USER, key, w!("pid"), RRF_RT_REG_DWORD, None, Some(&mut process as *mut _ as _), Some(&mut size));
        if read.is_err() || process == 0 {
            return false;
        }
        OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process).is_ok_and(|handle| CloseHandle(handle).is_ok())
    }
}

/// Starts or installs a game and says what the player should be told.
pub fn play(game: Option<&Fields>, quiet_steam: Option<&str>) -> Value {
    let failed = |title: String, detail: String| json!({ "state": "failed", "title": title, "detail": detail });
    let Some(game) = game else {
        return failed("Couldn't start that game".into(), "Sundown could not read it from your library. Try again in a moment.".into());
    };
    let name = game.get("Name").and_then(Value::as_str).unwrap_or_default();
    match target(game) {
        Target::Launcher { launcher, order, install } => {
            if launcher == Launcher::Steam && !install && let Some(client) = quiet_steam.filter(|_| !is_steam_running()) {
                execute(OsStr::new(client), Some("-silent"), None);
            }
            let is_given = match launcher {
                Launcher::BattleNet if !is_test() => battlenet::carry_out(game, install, &order, give),
                _ => give(&order),
            };
            match (is_given, install) {
                (true, true) => json!({ "state": "install" }),
                (true, false) => json!({ "state": "play" }),
                (false, true) => failed(
                    format!("Couldn't ask {} to install {name}", launcher.name()),
                    format!("Check that {} is installed and signed in, then try again.", launcher.name()),
                ),
                (false, false) => failed(format!("Couldn't start {name}"), "Its launcher did not answer. Start it yourself, then try again.".into()),
            }
        }
        Target::File(file) if execute(file.as_os_str(), None, file.parent()) => json!({ "state": "play" }),
        Target::File(_) => failed(
            format!("Couldn't start {name}"),
            "Windows would not start it. Open its folder from Game Settings and start it from there, or choose another file.".into(),
        ),
        Target::Broken(file) => failed(
            format!("Couldn't start {name}"),
            format!("{} is missing. If the game moved, choose its new file in Game Settings.", file.file_name().unwrap_or_default().display()),
        ),
        Target::None => failed(format!("Couldn't start {name}"), "Sundown has no file to start. Choose one in Game Settings.".into()),
    }
}

/// Opens a web page or a folder; anything else is refused.
pub fn open(what: &str) -> bool {
    let is_page = what.starts_with("https://") || what.starts_with("http://");
    (is_page || Path::new(what).is_dir()) && execute(OsStr::new(what), None, None)
}

/// The folder a game lies in: its own, or the one of its file.
pub fn folder(game: &Fields) -> Option<PathBuf> {
    let path = |name: &str| game.get(name).and_then(Value::as_str).filter(|p| !p.is_empty()).map(PathBuf::from);
    path("FolderLocation").filter(|p| p.is_dir()).or_else(|| {
        ["Executable", "LaunchScript"].into_iter().filter_map(path).filter_map(|p| p.parent().map(Path::to_owned)).find(|p| p.is_dir())
    })
}

/// Lets the player choose a file. Blocks, so it belongs on its own thread.
pub fn pick(owner: isize, title: &str, kind: &str, pattern: &str, folder: Option<&Path>) -> Option<PathBuf> {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let dialog: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_INPROC_SERVER).ok()?;
        let [title, kind, pattern] = [title, kind, pattern].map(HSTRING::from);
        dialog.SetTitle(&title).ok()?;
        dialog.SetFileTypes(&[COMDLG_FILTERSPEC { pszName: PCWSTR(kind.as_ptr()), pszSpec: PCWSTR(pattern.as_ptr()) }]).ok()?;
        if let Some(folder) = folder
            && let Ok(item) = SHCreateItemFromParsingName::<_, _, IShellItem>(&HSTRING::from(folder), None)
        {
            let _ = dialog.SetFolder(&item);
        }
        dialog.Show(Some(HWND(owner as _))).ok()?;
        let name = dialog.GetResult().ok()?.GetDisplayName(SIGDN_FILESYSPATH).ok()?;
        let path = name.to_string().ok().map(PathBuf::from);
        CoTaskMemFree(Some(name.0 as _));
        path
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn of(value: Value) -> Target {
        target(value.as_object().unwrap())
    }

    #[test]
    fn every_source_has_its_way_to_start() {
        let program = std::env::current_exe().unwrap();
        let steam = |address: &str, install| Target::Launcher { launcher: Launcher::Steam, order: Order::Address(address.into()), install };
        assert_eq!(of(json!({ "ImportedFrom": "Steam", "SteamID": 620, "IsInstalled": true })), steam("steam://rungameid/620", false));
        assert_eq!(of(json!({ "ImportedFrom": "Steam", "SteamID": 620, "IsSteamOwned": true })), steam("steam://install/620", true));
        assert_eq!(of(json!({ "ImportedFrom": "Steam", "SteamID": 620, "IsSteamFamily": true })), steam("steam://install/620", true));
        assert_eq!(
            of(json!({ "ImportedFrom": "Epic Games", "EpicAppId": "a b", "IsInstalled": true })),
            Target::Launcher { launcher: Launcher::Epic, order: Order::Address("com.epicgames.launcher://apps/a%20b?action=launch&silent=true".into()), install: false }
        );
        assert_eq!(of(json!({ "ImportedFrom": "Riot Games", "LaunchScript": program, "IsInstalled": true })), Target::File(program.clone()));
        assert_eq!(
            of(json!({ "ImportedFrom": "Steam", "SteamID": 620, "IsInstalled": true, "UseExecutableOverride": true, "Executable": program })),
            Target::File(program.clone())
        );
        assert_eq!(of(json!({ "ImportedFrom": "Heuristic Scan", "Executable": program, "IsInstalled": false })), Target::Broken(program));
        assert_eq!(of(json!({ "ImportedFrom": "Manual", "Executable": "C:\\nicht\\da.exe" })), Target::Broken("C:\\nicht\\da.exe".into()));
        assert_eq!(of(json!({ "ImportedFrom": "Manual" })), Target::None);
    }

    #[test]
    fn us_041_epic_installs_only_a_game_whose_full_name_is_known() {
        let game = |installed: bool| json!({ "ImportedFrom": "Epic Games", "EpicAppId": "a b", "EpicNamespace": "n", "EpicItemId": "i", "IsInstalled": installed });
        let address = |action: &str| Order::Address(format!("com.epicgames.launcher://apps/n%3Ai%3Aa%20b?action={action}"));
        assert_eq!(of(game(false)), Target::Launcher { launcher: Launcher::Epic, order: address("install"), install: true });
        assert_eq!(of(game(true)), Target::Launcher { launcher: Launcher::Epic, order: address("launch&silent=true"), install: false });
        assert_eq!(uninstaller(game(true).as_object().unwrap()), Some((Launcher::Epic, address("uninstall"))));
        assert_eq!(uninstaller(game(false).as_object().unwrap()), None);
        assert_eq!(of(json!({ "ImportedFrom": "Epic Games", "EpicAppId": "a", "IsInstalled": false })), Target::None);
    }

    #[test]
    fn us_040_battle_net_is_asked_through_its_own_programs() {
        let game = |installed: bool| json!({ "ImportedFrom": "Battle.net", "BattleNetUid": "otter", "BattleNetStartName": "Ott", "IsInstalled": installed });
        let asks = |target: Target| match target {
            Target::Launcher { launcher: Launcher::BattleNet, order: Order::Program { arguments, .. }, install } => (arguments, install),
            other => panic!("{other:?}"),
        };
        assert_eq!(asks(of(game(true))), ("--exec=\"launch Ott\"".into(), false));
        assert_eq!(asks(of(game(false))), ("--install --game=otter".into(), true));
        assert_eq!(uninstalls(game(true).as_object().unwrap()), Some("Battle.net"));
        assert_eq!(uninstalls(game(false).as_object().unwrap()), None);
        let program = std::env::current_exe().unwrap();
        let own = json!({ "ImportedFrom": "Battle.net", "BattleNetUid": "otter", "IsInstalled": true, "UseExecutableOverride": true, "Executable": program });
        assert_eq!(of(own), Target::File(program));
    }

    #[test]
    fn us_041a_only_an_installed_game_of_a_launcher_can_be_uninstalled() {
        let of = |value: Value| uninstaller(value.as_object().unwrap());
        let address = Some((Launcher::Steam, Order::Address("steam://uninstall/620".into())));
        assert_eq!(of(json!({ "ImportedFrom": "Steam", "SteamID": 620, "IsInstalled": true })), address);
        assert_eq!(of(json!({ "ImportedFrom": "Steam", "SteamID": 620, "IsInstalled": false, "IsSteamOwned": true })), None);
        assert_eq!(of(json!({ "ImportedFrom": "Steam", "IsInstalled": true })), None);
        assert_eq!(of(json!({ "ImportedFrom": "Epic Games", "SteamID": 620, "EpicAppId": "a", "IsInstalled": true })), None);
        assert_eq!(of(json!({ "ImportedFrom": "Heuristic Scan", "SteamID": 620, "IsInstalled": true })), None);
    }
}
