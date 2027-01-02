use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{LazyLock, Mutex};
use std::time::{Duration, Instant};

use serde_json::Value;
use windows::Win32::Globalization::GetUserDefaultLocaleName;

use crate::bells::{ABSENCE, Bells};
use crate::contents::measure;
use crate::focus;
use crate::install::{Install, Launcher, News, Pace, Tell};
use crate::launch::Order;
use crate::library::Fields;
use crate::programs;

/// Battle.net writes its list several times in a row.
const SETTLE: Duration = Duration::from_secs(1);
/// How often to measure a game that is being installed.
const PROGRESS: Duration = Duration::from_secs(2);
/// Measuring a game with many files takes its time, so it rests this many times as long in between.
const REST: u32 = 10;
/// How often a list that cannot be read is tried again at once, before that waits for the next write.
const TRIES: u32 = 5;

/// The app itself and the service that installs for it stand in the same list as the games.
const APP: [&str; 2] = ["battle.net", "bna"];
const AGENT: &str = "agent";

/// How long a start may take, with Battle.net opening and signing in first.
const PATIENCE: Duration = Duration::from_secs(90);
/// How long Battle.net's window has to be there before it hears what it is told.
const WAKES: Duration = Duration::from_secs(2);
/// Battle.net still counts a game as installed for so long after it has removed it.
const FORGETS: Duration = Duration::from_secs(10);
/// How long to wait for the other edition to be chosen.
const CHOOSES: Duration = Duration::from_millis(1500);
/// How long after the start of a game Battle.net's window is waited for, and how long it is left alone.
const LINGERS: Duration = Duration::from_secs(15);
const SHOWS: Duration = Duration::from_secs(2);

/// The languages Battle.net knows.
const LANGUAGES: [&str; 15] =
    ["enUS", "enGB", "deDE", "frFR", "esES", "esMX", "itIT", "ptBR", "ptPT", "ruRU", "plPL", "koKR", "zhTW", "zhCN", "jaJP"];

/// Counts the starts. A later one ends the care for the one before.
static STARTS: AtomicU32 = AtomicU32::new(0);
/// When games were seen to be gone.
static GONE: LazyLock<Mutex<HashMap<String, Instant>>> = LazyLock::new(Mutex::default);

/// A made-up Battle.net, named by the variable CODEC_BATTLENET. A test never looks at the real one.
fn made_up() -> Option<PathBuf> {
    if cfg!(test) {
        return Some("C:\\made-up".into());
    }
    std::env::var_os("CODEC_BATTLENET").filter(|root| !root.is_empty()).map(PathBuf::from)
}

fn beneath(variable: &str) -> PathBuf {
    std::env::var_os(variable).map(PathBuf::from).unwrap_or_default()
}

fn agent() -> PathBuf {
    made_up().unwrap_or_else(|| beneath("ProgramData").join("Battle.net")).join("Agent")
}

/// What Battle.net's list says about one product.
#[derive(Clone, Debug, Default, PartialEq)]
struct Product {
    uid: String,
    folder: Option<PathBuf>,
    region: String,
    edition: String,
    is_installed: bool,
    is_playable: bool,
    /// The bytes to load and those that are left. Both are 0 until a download was paused for the first time.
    total: u64,
    left: u64,
    /// 0 installs or updates, 3 removes.
    operation: Option<u64>,
}

impl Product {
    fn is_coming(&self) -> bool {
        !self.is_installed && self.operation == Some(0) && self.folder.is_some() && !self.is_own()
    }

    fn is_own(&self) -> bool {
        self.uid == AGENT || APP.contains(&self.uid.as_str())
    }
}

enum Field<'a> {
    Number(u64),
    Bytes(&'a [u8]),
    Other,
}

/// The fields of a protobuf message. None when it is cut off or is none.
fn fields(mut rest: &[u8]) -> Option<Vec<(u64, Field<'_>)>> {
    fn number(rest: &mut &[u8]) -> Option<u64> {
        let mut value = 0;
        for shift in (0..64).step_by(7) {
            let (&part, after) = rest.split_first()?;
            *rest = after;
            value |= u64::from(part & 127) << shift;
            if part < 128 {
                return Some(value);
            }
        }
        None
    }
    fn take<'a>(rest: &mut &'a [u8], length: u64) -> Option<&'a [u8]> {
        let (taken, after) = rest.split_at_checked(usize::try_from(length).ok()?)?;
        *rest = after;
        Some(taken)
    }
    let mut found = Vec::new();
    while !rest.is_empty() {
        let key = number(&mut rest)?;
        let field = match key & 7 {
            0 => Field::Number(number(&mut rest)?),
            1 => take(&mut rest, 8).map(|_| Field::Other)?,
            2 => {
                let length = number(&mut rest)?;
                Field::Bytes(take(&mut rest, length)?)
            }
            5 => take(&mut rest, 4).map(|_| Field::Other)?,
            _ => return None,
        };
        found.push((key >> 3, field));
    }
    Some(found)
}

/// Every product in the list. None when it is not whole.
fn products(list: &[u8]) -> Option<Vec<Product>> {
    let mut all = Vec::new();
    for (place, field) in fields(list)? {
        if let (1, Field::Bytes(content)) = (place, field) {
            let mut product = Product::default();
            fill(&mut product, content, &[])?;
            if !product.uid.is_empty() {
                all.push(product);
            }
        }
    }
    (!all.is_empty()).then_some(all)
}

/// Takes over what a message holds that lies at this path inside the entry of a product.
fn fill(product: &mut Product, content: &[u8], path: &[u64]) -> Option<()> {
    for (place, field) in fields(content)? {
        let path = [path, &[place]].concat();
        match field {
            Field::Bytes(inner) if matches!(path[..], [3] | [4] | [4, 1] | [4, 4] | [5]) => fill(product, inner, &path)?,
            Field::Bytes(text) => {
                let text = || String::from_utf8_lossy(text).into_owned();
                match path[..] {
                    [1] => product.uid = text(),
                    [3, 1] => product.folder = Some(PathBuf::from(text().replace('/', "\\"))).filter(|folder| folder.is_absolute()),
                    [3, 2] => product.region = text(),
                    [3, 13] => product.edition = text(),
                    _ => {}
                }
            }
            Field::Number(value) => match path[..] {
                [4, 1, 1] => product.is_installed = value != 0,
                [4, 1, 2] => product.is_playable = value != 0,
                [4, 4, 4] => product.total = value,
                [4, 4, 5] => product.left = value,
                [5, 1] => product.operation = Some(value),
                _ => {}
            },
            Field::Other => {}
        }
    }
    Some(())
}

fn read(agent: &Path) -> Option<Vec<Product>> {
    products(&std::fs::read(agent.join("product.db")).ok()?)
}

fn find(uid: &str) -> Option<Product> {
    read(&agent())?.into_iter().find(|product| product.uid == uid)
}

fn program() -> PathBuf {
    let listed = APP.into_iter().find_map(find).and_then(|app| app.folder);
    listed.unwrap_or_else(|| beneath("ProgramFiles(x86)").join("Battle.net")).join("Battle.net.exe")
}

/// A made-up Battle.net always runs.
fn is_running() -> bool {
    made_up().is_some() || programs::is_running(&["Battle.net.exe"])
}

/// Whether closing the window leaves Battle.net running. The player can set it to quit instead, which would end a download
/// as well. Its settings also hold account names, so nothing else is taken from them.
pub fn rests_when_closed() -> bool {
    let folder = made_up().unwrap_or_else(|| beneath("APPDATA").join("Battle.net"));
    std::fs::read(folder.join("Battle.net.config")).is_ok_and(|settings| hides_on_close(&settings))
}

fn hides_on_close(settings: &[u8]) -> bool {
    fn find(value: &Value) -> Option<&Value> {
        let fields = value.as_object()?;
        fields.get("HideOnClose").or_else(|| fields.values().find_map(find))
    }
    let Ok(settings) = serde_json::from_slice::<Value>(settings) else { return false };
    find(&settings).is_none_or(|hides| *hides == Value::Bool(true) || hides.as_str().is_some_and(|hides| hides.eq_ignore_ascii_case("true")))
}

#[derive(Clone, Copy, PartialEq)]
pub enum Wish {
    Start,
    Install,
    Uninstall,
}

/// What can stand on a command line without quotes.
fn plain(text: &str) -> bool {
    !text.is_empty() && text.bytes().all(|unit| unit.is_ascii_alphanumeric() || b"_-.".contains(&unit))
}

fn text<'a>(game: &'a Fields, name: &str) -> Option<&'a str> {
    game.get(name).and_then(Value::as_str).filter(|text| plain(text))
}

/// The program that does something with a game, and what it has to be told. A game without a known start name only gets
/// its page opened.
pub fn order(game: &Fields, wish: Wish) -> Option<Order> {
    let uid = text(game, "BattleNetUid")?;
    Some(match wish {
        Wish::Start => {
            let asks = text(game, "BattleNetStartName").map_or_else(|| format!("launch_uid {uid}"), |name| format!("launch {name}"));
            Order::Program { file: program(), arguments: format!("--exec=\"{asks}\"") }
        }
        Wish::Install => {
            let region = read(&agent()).as_deref().and_then(region).map(|region| format!(" --installregion={region}"));
            Order::Program { file: program(), arguments: format!("--install --game={uid}{}", region.unwrap_or_default()) }
        }
        Wish::Uninstall => {
            let name = game.get("Name").and_then(Value::as_str).unwrap_or(uid).replace(['"', '\\'], "");
            let arguments = format!("--lang={} --uid={uid} --displayname=\"{name}\"", language(&locale()));
            Order::Program { file: agent().join("Blizzard Uninstaller.exe"), arguments }
        }
    })
}

/// Where the account of this PC plays, as far as an installed game tells. The app itself always says "us".
fn region(products: &[Product]) -> Option<String> {
    let game = products.iter().find(|product| product.is_installed && !product.is_own() && plain(&product.region))?;
    Some(game.region.to_uppercase())
}

fn locale() -> String {
    let mut name = [0; 85];
    let length = unsafe { GetUserDefaultLocaleName(&mut name) };
    String::from_utf16_lossy(&name[..(length.max(1) - 1) as usize])
}

/// The language of Battle.net that comes closest to the one of Windows, such as "de-AT".
fn language(locale: &str) -> &'static str {
    let wanted = locale.replace('-', "");
    let same = |length: usize| LANGUAGES.into_iter().find(|known| wanted.get(..length).is_some_and(|start| known.starts_with(start)));
    same(4).or_else(|| same(2)).unwrap_or("enUS")
}

/// How far something is that Battle.net was asked for. While it is still opening it hears nothing, so it is asked again
/// once its window is there.
struct Asked {
    begun: Instant,
    last: Instant,
    opened: Option<Instant>,
    /// Battle.net may have missed it.
    is_unsure: bool,
    every: Duration,
    times: u32,
}

#[derive(Debug, PartialEq)]
enum Step {
    Wait,
    Again,
    Done,
    GiveUp,
}

impl Asked {
    fn new(now: Instant, is_unsure: bool, every: Duration, times: u32) -> Self {
        Self { begun: now, last: now, opened: None, is_unsure, every, times }
    }

    fn step(&mut self, now: Instant, is_done: bool, is_open: bool) -> Step {
        if is_done {
            return Step::Done;
        }
        if now - self.begun >= PATIENCE || !self.is_unsure || self.times == 0 {
            return if now - self.begun >= PATIENCE { Step::GiveUp } else { Step::Wait };
        }
        if !is_open {
            self.opened = None;
            return Step::Wait;
        }
        let opened = *self.opened.get_or_insert(now);
        if now - opened < WAKES || now - self.last < self.every {
            return Step::Wait;
        }
        self.last = now;
        self.times -= 1;
        Step::Again
    }
}

/// Gives an order to Battle.net and sees to it that it is heard. A game that has started gets Battle.net's window out of its way.
pub fn carry_out(game: &Fields, install: bool, order: &Order, execute: fn(&Order) -> bool) -> bool {
    let was_open = focus::is_shown(Launcher::BattleNet);
    let Some(uid) = text(game, "BattleNetUid").map(str::to_owned) else { return false };
    let choice = (!install && game.get("BattleNetSharesStart").and_then(Value::as_bool) == Some(true))
        .then(|| Order::Program { file: program(), arguments: format!("--exec=\"launch_uid {uid}\"") });
    let order = order.clone();
    let ask = move || {
        if let Some(choice) = &choice {
            execute(choice);
            std::thread::sleep(CHOOSES);
        }
        execute(&order)
    };
    let turn = STARTS.fetch_add(1, Ordering::SeqCst) + 1;
    if !ask() {
        return false;
    }
    let is_current = move || STARTS.load(Ordering::SeqCst) == turn;
    let now = Instant::now();
    if install {
        let is_forgetting = GONE.lock().unwrap().get(&uid).is_some_and(|gone| now - *gone < FORGETS);
        let asked = Asked::new(now, !was_open || is_forgetting, FORGETS, 1);
        std::thread::spawn(move || follow_up(asked, is_current, ask, || find(&uid).is_some()));
    } else if let (Some(_), Some(folder)) = (text(game, "BattleNetStartName"), game.get("FolderLocation").and_then(Value::as_str).map(PathBuf::from)) {
        let asked = Asked::new(now, !was_open, Duration::from_secs(5), u32::MAX);
        std::thread::spawn(move || {
            // An update has to end first, and the player sees that in Battle.net.
            let is_updating = || find(&uid).is_some_and(|product| product.operation == Some(0) && !product.is_playable);
            if follow_up(asked, || is_current() && !is_updating(), ask, || programs::runs_from(&folder)) {
                make_way(is_current);
            }
        });
    }
    true
}

/// Waits until it is done and asks again where that is needed. False when it was not done in time or something else came up.
fn follow_up(mut asked: Asked, is_wanted: impl Fn() -> bool, ask: impl Fn() -> bool, is_done: impl Fn() -> bool) -> bool {
    while is_wanted() {
        match asked.step(Instant::now(), is_done(), focus::is_shown(Launcher::BattleNet)) {
            Step::Done => return true,
            Step::GiveUp => return false,
            Step::Again => drop(ask()),
            Step::Wait => {}
        }
        std::thread::sleep(Duration::from_secs(1));
    }
    false
}

/// Battle.net comes to the front when a game starts and again when it ends, but not once its window was closed in between.
fn make_way(is_current: impl Fn() -> bool) {
    let begun = Instant::now();
    std::thread::sleep(SHOWS);
    while is_current() && begun.elapsed() < LINGERS && !focus::put_away(Launcher::BattleNet) {
        std::thread::sleep(Duration::from_millis(500));
    }
}

/// Tells whenever Battle.net begins or finishes installing a game or has removed one. Sleeps until Windows reports that
/// something in the folder of its list was written.
pub fn watch(tell: Tell) {
    std::thread::spawn(move || follow(&agent(), tell));
}

/// What decides which games there are and whether they can be played.
fn outline(products: &[Product]) -> Vec<(String, Option<PathBuf>, String, bool)> {
    let games = products.iter().filter(|product| !product.is_own());
    let mut all: Vec<_> = games.map(|game| (game.uid.clone(), game.folder.clone(), game.edition.clone(), game.is_installed)).collect();
    all.sort();
    all
}

/// Counts what is there of a game on its way. Battle.net names its size only once it was paused, so a size is kept.
#[derive(Default)]
struct Meter {
    total: u64,
    /// What the folder held before, when another edition lies there.
    before: Option<u64>,
    pace: Pace,
}

impl Meter {
    fn hear(&mut self, product: &Product) {
        if product.total > 0 {
            self.total = product.total;
        }
    }

    fn install(&mut self, product: &Product, there: u64, is_shared: bool, now: Instant) -> Install {
        let loaded = product.total.saturating_sub(product.left);
        let before = *self.before.get_or_insert(if is_shared { there.saturating_sub(loaded) } else { 0 });
        let there = there.saturating_sub(before);
        let speed = self.pace.speed(now, there);
        // The files take a little more room than what Battle.net counts.
        let (done, share) = match self.total {
            0 => (there, 0.0),
            total => (there.min(total), (there as f64 / total as f64).min(0.99)),
        };
        Install { launcher: Launcher::BattleNet, id: product.uid.clone(), done, total: self.total, share, speed }
    }
}

fn follow(agent: &Path, tell: impl Fn(News)) {
    let mut all = Vec::<Product>::new();
    let mut told = Vec::new();
    let mut meters = HashMap::<String, Meter>::new();
    let mut measured = Vec::<Product>::new();
    let mut due = Instant::now();
    let mut failed = 0;
    let mut is_first = true;
    loop {
        // Before looking, so that nothing slips through in between.
        let bells = Bells::hang(&[agent.to_owned()]);
        match read(agent) {
            Some(now) => {
                let (before, after) = (outline(&all), outline(&now));
                if before != after && !is_first {
                    let gone = before.into_iter().filter(|old| !after.iter().any(|new| new.0 == old.0));
                    GONE.lock().unwrap().extend(gone.map(|game| (game.0, Instant::now())));
                    tell(News::Changed);
                }
                (all, failed) = (now, 0);
            }
            None => failed += 1,
        }
        is_first = false;
        meters.retain(|uid, _| all.iter().any(|product| product.uid == *uid && !product.is_installed));
        for product in all.iter().filter(|product| !product.is_installed && !product.is_own()) {
            meters.entry(product.uid.clone()).or_default().hear(product);
        }
        // The list stays as it is when Battle.net ends, so as long as a game is on its way, Battle.net has to be looked for too.
        let on_their_way: Vec<_> = all.iter().filter(|product| product.is_coming()).cloned().collect();
        let is_moving = !on_their_way.is_empty() && is_running();
        let begin = Instant::now();
        // A write in between rings the bell, but only another state is a reason to measure early.
        let is_due = !is_moving || on_their_way != measured || begin >= due;
        if is_due {
            let mut installing = Vec::new();
            for product in on_their_way.iter().filter(|_| is_moving) {
                let Some(folder) = &product.folder else { continue };
                let is_shared = all.iter().any(|other| other.is_installed && other.folder.as_ref() == Some(folder));
                let there = measure(folder, "");
                installing.push(meters.entry(product.uid.clone()).or_default().install(product, there, is_shared, Instant::now()));
            }
            due = Instant::now() + PROGRESS.max(begin.elapsed() * REST);
            if installing != told {
                told = installing.clone();
                tell(News::Installing(installing));
            }
        }
        let is_waiting = !on_their_way.is_empty();
        measured = if is_moving { on_their_way } else { Vec::new() };
        let rest = due.saturating_duration_since(Instant::now()).saturating_sub(SETTLE);
        bells.wait(if is_moving {
            Some(rest)
        } else if failed > 0 && failed <= TRIES && bells.count() > 0 {
            Some(SETTLE)
        } else {
            (failed > 0 || is_waiting || bells.count() == 0).then_some(ABSENCE)
        });
        std::thread::sleep(SETTLE);
    }
}

#[cfg(test)]
mod tests {
    use std::sync::mpsc;

    use serde_json::json;

    use super::*;
    use crate::file::test_folder;

    fn number(mut value: u64) -> Vec<u8> {
        let mut bytes = Vec::new();
        while value > 127 {
            bytes.push(value as u8 | 128);
            value >>= 7;
        }
        bytes.push(value as u8);
        bytes
    }

    fn count(place: u64, value: u64) -> Vec<u8> {
        [number(place << 3), number(value)].concat()
    }

    fn bytes(place: u64, content: &[u8]) -> Vec<u8> {
        [number(place << 3 | 2), number(content.len() as u64), content.to_vec()].concat()
    }

    /// An entry as Battle.net writes it: the fields of a state come only when there is something to say.
    fn entry(uid: &str, folder: &Path, region: &str, installed: bool, sizes: Option<(u64, u64)>, operation: Option<u64>) -> Vec<u8> {
        let folder = folder.to_string_lossy().replace('\\', "/");
        let place = [bytes(1, folder.as_bytes()), bytes(2, region.as_bytes()), count(40, 7)].concat();
        let mut state = bytes(1, &[count(1, installed.into()), count(2, installed.into())].concat());
        if let Some((total, left)) = sizes {
            let progress = [number(2 << 3 | 1), 0.5f64.to_le_bytes().to_vec()].concat();
            state.extend(bytes(4, &[progress, count(4, total), count(5, left)].concat()));
        }
        let mut product = [bytes(1, uid.as_bytes()), bytes(2, b"code"), bytes(3, &place), bytes(4, &state)].concat();
        if let Some(operation) = operation {
            product.extend(bytes(5, &count(1, operation)));
        }
        bytes(1, &product)
    }

    fn app() -> Vec<u8> {
        entry("battle.net", Path::new("C:\\App"), "us", true, None, None)
    }

    #[test]
    fn us_041_every_state_of_a_game_is_read_and_only_a_first_install_is_on_its_way() {
        let folder = Path::new("D:\\Games\\Otter");
        let read = |installed, sizes, operation| products(&[app(), entry("otter", folder, "eu", installed, sizes, operation)].concat()).unwrap().remove(1);
        let confirmed = read(false, None, Some(0));
        assert_eq!((confirmed.uid.as_str(), confirmed.folder.as_deref(), confirmed.region.as_str()), ("otter", Some(folder), "eu"));
        assert!(confirmed.is_coming());
        let paused = read(false, Some((1000, 600)), None);
        assert_eq!((paused.total, paused.left, paused.is_coming()), (1000, 600, false));
        assert!(!read(true, None, None).is_coming());
        assert!(!read(true, Some((1000, 600)), Some(0)).is_coming());
        assert!(!read(true, None, Some(3)).is_coming());
        assert!(!products(&entry("agent", folder, "us", false, None, Some(0))).unwrap()[0].is_coming());
    }

    #[test]
    fn us_012_a_list_that_is_cut_off_or_empty_is_no_list() {
        let list = [app(), entry("otter", Path::new("D:\\Otter"), "eu", true, None, None)].concat();
        assert_eq!(products(&list).unwrap().len(), 2);
        let first = app().len();
        assert!((0..list.len()).filter(|&end| end != first).all(|end| products(&list[..end]).is_none()));
        assert!(products(b"{\"not\": \"protobuf\"}").is_none());
    }

    #[test]
    fn us_040_every_order_names_the_game_the_way_battle_net_expects_it() {
        let game = |name: Option<&str>| json!({ "Name": "The \"Otter\"", "BattleNetUid": "otter_beta", "BattleNetStartName": name }).as_object().unwrap().clone();
        let asks = |game: &Fields, wish| match order(game, wish) {
            Some(Order::Program { file, arguments }) => (file.file_name().unwrap().to_str().unwrap().to_owned(), arguments),
            other => panic!("{other:?}"),
        };
        let battle_net = |arguments: &str| ("Battle.net.exe".to_owned(), arguments.to_owned());
        assert_eq!(asks(&game(Some("OttB")), Wish::Start), battle_net("--exec=\"launch OttB\""));
        assert_eq!(asks(&game(None), Wish::Start), battle_net("--exec=\"launch_uid otter_beta\""));
        assert_eq!(asks(&game(Some("a\" --b")), Wish::Start), battle_net("--exec=\"launch_uid otter_beta\""));
        assert_eq!(asks(&game(None), Wish::Install), battle_net("--install --game=otter_beta"));
        let (file, arguments) = asks(&game(None), Wish::Uninstall);
        assert_eq!(file, "Blizzard Uninstaller.exe");
        assert!(arguments.ends_with(" --uid=otter_beta --displayname=\"The Otter\""));
        assert_eq!(order(json!({ "BattleNetUid": "a b" }).as_object().unwrap(), Wish::Start), None);
    }

    #[test]
    fn us_041_the_region_is_that_of_an_installed_game_and_never_that_of_the_app() {
        let folder = Path::new("D:\\Otter");
        let of = |more: &[u8]| region(&products(&[app(), more.to_vec()].concat()).unwrap());
        assert_eq!(of(&entry("otter", folder, "eu", true, None, None)), Some("EU".into()));
        assert_eq!(of(&entry("otter", folder, "eu", false, None, Some(0))), None);
        assert_eq!(of(&[]), None);
    }

    #[test]
    fn us_041a_the_uninstaller_speaks_the_language_of_windows_as_far_as_it_can() {
        assert_eq!(["de-DE", "de-AT", "es-MX", "nl-NL", ""].map(language), ["deDE", "deDE", "esMX", "enUS", "enUS"]);
    }

    #[test]
    fn us_041_the_window_is_only_closed_when_battle_net_goes_on_without_it() {
        assert!(hides_on_close(br#"{"Client":{"Other":"x"}}"#));
        assert!(hides_on_close(br#"{"Client":{"HideOnClose":"true"}}"#));
        assert!(!hides_on_close(br#"{"Client":{"HideOnClose":"false"}}"#));
        assert!(!hides_on_close(b"{\"Client\":"));
    }

    #[test]
    fn us_040_a_start_is_asked_for_again_only_while_battle_net_was_opening() {
        let begun = Instant::now();
        let after = |seconds| begun + Duration::from_secs(seconds);
        let mut cold = Asked::new(begun, true, Duration::from_secs(5), u32::MAX);
        assert_eq!(cold.step(after(20), false, false), Step::Wait);
        assert_eq!(cold.step(after(21), false, true), Step::Wait);
        assert_eq!(cold.step(after(23), false, true), Step::Again);
        assert_eq!(cold.step(after(26), false, true), Step::Wait);
        assert_eq!(cold.step(after(28), false, true), Step::Again);
        assert_eq!(cold.step(after(29), true, true), Step::Done);
        assert_eq!(cold.step(after(90), false, true), Step::GiveUp);

        let mut open = Asked::new(begun, false, Duration::from_secs(5), u32::MAX);
        assert_eq!(open.step(after(30), false, true), Step::Wait);
        let mut once = Asked::new(begun, true, Duration::from_secs(5), 1);
        assert_eq!(once.step(after(1), false, true), Step::Wait);
        assert_eq!([6, 20].map(|seconds| once.step(after(seconds), false, true)), [Step::Again, Step::Wait]);
    }

    #[test]
    fn us_041_a_size_is_kept_once_it_was_seen_and_another_edition_does_not_count() {
        let now = Instant::now();
        let product = |total, left| Product { uid: "otter".into(), total, left, ..Product::default() };
        let mut meter = Meter::default();
        let first = meter.install(&product(0, 0), 300, false, now);
        assert_eq!((first.done, first.total, first.share), (300, 0, 0.0));
        meter.hear(&product(1000, 700));
        meter.hear(&product(0, 0));
        let later = meter.install(&product(0, 0), 500, false, now + Duration::from_secs(2));
        assert_eq!((later.done, later.total, later.share, later.speed), (500, 1000, 0.5, 100));
        let end = meter.install(&product(0, 0), 1030, false, now + Duration::from_secs(4));
        assert_eq!((end.done, end.share), (1000, 0.99));

        let mut beside = Meter::default();
        assert_eq!(beside.install(&product(0, 0), 8000, true, now).done, 0);
        assert_eq!(beside.install(&product(0, 0), 8200, true, now).done, 200);
    }

    #[test]
    fn us_012_what_battle_net_does_is_told_within_seconds_and_only_once() {
        let agent = test_folder("battlenet-watch");
        let (list, game) = (agent.join("product.db"), agent.join("game"));
        std::fs::create_dir_all(&game).unwrap();
        std::fs::write(&list, app()).unwrap();
        let (tell, told) = mpsc::channel();
        let place = agent.clone();
        std::thread::spawn(move || follow(&place, move |news| drop(tell.send(news))));
        assert!(told.recv_timeout(Duration::from_millis(300)).is_err());
        let next = || told.recv_timeout(Duration::from_secs(5)).unwrap();
        let write = |installed, sizes, operation| std::fs::write(&list, [app(), entry("otter", &game, "eu", installed, sizes, operation)].concat()).unwrap();

        std::fs::write(game.join("big.bin"), vec![0; 250]).unwrap();
        write(false, None, Some(0));
        assert_eq!(next(), News::Changed);
        let at = |done, total, share| Install { launcher: Launcher::BattleNet, id: "otter".into(), done, total, share, speed: 0 };
        assert_eq!(next(), News::Installing(vec![at(250, 0, 0.0)]));
        std::fs::write(game.join("big.bin"), vec![0; 500]).unwrap();
        let News::Installing(installing) = next() else { panic!("the game is still on its way") };
        assert_eq!((installing[0].done, installing[0].total), (500, 0));

        write(false, Some((1000, 500)), None);
        let mut news = next();
        while matches!(&news, News::Installing(installing) if !installing.is_empty()) {
            news = next();
        }
        assert_eq!(news, News::Installing(vec![]));
        write(true, None, None);
        assert_eq!(next(), News::Changed);

        std::fs::write(&list, b"\x0a\xff").unwrap();
        std::thread::sleep(SETTLE * 2);
        write(true, None, Some(3));
        assert!(told.recv_timeout(Duration::from_millis(2500)).is_err());
        std::fs::write(&list, app()).unwrap();
        assert_eq!(next(), News::Changed);
        assert!(GONE.lock().unwrap().contains_key("otter"));
    }
}
