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
const OWN: [&str; 2] = ["agent", "bna"];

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
        OWN.contains(&self.uid.as_str())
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
    let listed = find("bna").and_then(|app| app.folder);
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
