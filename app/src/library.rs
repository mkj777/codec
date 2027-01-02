use std::collections::{HashMap, HashSet};
use std::fs::File;
use std::io::{self, Read, Seek, SeekFrom};
use std::ops::Range;
use std::path::Path;
use std::sync::{Arc, Mutex};

use serde::Deserialize;
use serde_json::value::RawValue;
use serde_json::{Map, Value};

use crate::file::{Outcome, SafeFile, Stamp, found, stamp, stamp_of, text};

pub type Fields = Map<String, Value>;

/// What the shelf and the rail need of every game. Everything else is read when a game's page opens.
const LISTED: [&str; 20] = [
    "Id", "Name", "ImportedFrom", "IsInstalled", "IsSteamOwned", "IsSteamFamily", "IsFavorite", "IsHidden", "IsFullyImported",
    "LibCapsuleCache", "LibIconCache", "LastPlayedUtc", "DateAdded", "FolderSize", "Executable",
    "TimeToCompleteMainStory", "SteamID", "EpicAppId", "BattleNetUid", "InstalledUtc",
];

struct Entry {
    id: String,
    place: Range<usize>,
}

/// The player's games. They stay on disk; in memory is only where each one lies and what is not saved yet.
pub struct Library {
    file: Arc<SafeFile>,
    /// The state of the file that the places belong to.
    stamp: Stamp,
    entries: Vec<Entry>,
    /// The content of the backup, as long as it could not be written back.
    recovered: Option<Vec<u8>>,
    changes: HashMap<String, Fields>,
    added: Vec<String>,
    gone: HashSet<String>,
}

/// The next state of the file, and what is saved once it is there.
struct Draft {
    content: Vec<u8>,
    entries: Vec<Entry>,
    changes: HashMap<String, Fields>,
    gone: HashSet<String>,
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct Identity {
    id: String,
}

/// Every game in the content of the file, with the place it lies in.
fn places(content: &[u8]) -> serde_json::Result<Vec<(Entry, &str)>> {
    let start = content.len() - text(content).len();
    let base = text(content).as_ptr() as usize;
    let games: Vec<&RawValue> = serde_json::from_slice(text(content))?;
    let place = |game: &RawValue| start + game.get().as_ptr() as usize - base;
    Ok(games
        .into_iter()
        .filter_map(|game| {
            let Identity { id } = serde_json::from_str(game.get()).ok()?;
            Some((Entry { id, place: place(game)..place(game) + game.get().len() }, game.get()))
        })
        .collect())
}

impl Library {
    /// Opens the library and returns the listed fields of its games as a JSON array.
    pub fn open(path: &Path) -> (Self, Outcome, String) {
        let mut file = SafeFile::new(path.to_owned());
        let mut stamp = stamp(path);
        let (outcome, content) = file.load(|content| serde_json::from_slice::<Vec<&RawValue>>(content).is_ok());
        let content = content.unwrap_or_default();
        let mut recovered = None;
        if outcome == Outcome::Recovered {
            stamp = file.save(&content).unwrap_or_else(|_| {
                recovered = Some(content.clone());
                None
            });
        }
        let mut entries = Vec::new();
        let mut listed = String::from("[");
        for (entry, source) in places(&content).unwrap_or_default() {
            entries.push(entry);
            if listed.len() > 1 {
                listed.push(',');
            }
            append_listed(&mut listed, source);
        }
        listed.push(']');
        let (file, changes) = (Arc::new(file), HashMap::new());
        let library = Self { file, stamp, entries, recovered, changes, added: Vec::new(), gone: HashSet::new() };
        (library, outcome, listed)
    }

    /// The file as it is now. Its games are looked for again when somebody has written it since.
    fn follow(&mut self) -> io::Result<Option<File>> {
        let Some(mut file) = found(File::open(&self.file.path))? else {
            return if self.stamp.is_none() { Ok(None) } else { Err(io::ErrorKind::NotFound.into()) };
        };
        let now = stamp_of(&file.metadata()?);
        if now != self.stamp {
            let mut content = Vec::new();
            file.read_to_end(&mut content)?;
            let entries = places(&content)?.into_iter().map(|(entry, _)| entry).collect();
            self.adopt(entries, now);
        }
        Ok(Some(file))
    }

    /// Takes over which games the file holds. One that it does not hold is still to be added when its whole record is
    /// here; anything less is a late change to a game that is gone.
    fn adopt(&mut self, entries: Vec<Entry>, stamp: Stamp) {
        self.entries = entries;
        self.stamp = stamp;
        self.recovered = None;
        let there: HashSet<&str> = self.entries.iter().map(|entry| entry.id.as_str()).collect();
        self.added.retain(|id| !there.contains(id.as_str()));
        self.changes.retain(|id, set| {
            let is_new = !there.contains(id.as_str()) && !self.added.contains(id);
            if is_new && set.contains_key("Id") {
                self.added.push(id.clone());
            }
            !is_new || set.contains_key("Id")
        });
    }

    pub fn game(&mut self, id: &str) -> Option<Fields> {
        let file = self.follow().ok()?;
        let mut game = Fields::new();
        if let Some(entry) = self.entries.iter().find(|e| e.id == id) {
            let content = match file {
                Some(mut file) => {
                    file.seek(SeekFrom::Start(entry.place.start as u64)).ok()?;
                    let mut content = vec![0; entry.place.len()];
                    file.read_exact(&mut content).ok()?;
                    content
                }
                None => self.recovered.as_ref()?.get(entry.place.clone())?.to_vec(),
            };
            game = serde_json::from_slice(&content).ok()?;
        }
        game.extend(self.changes.get(id).cloned().unwrap_or_default());
        (!game.is_empty() && !self.gone.contains(id)).then_some(game)
    }

    /// Changes a game that is there. Only a whole record, which names its `Id`, adds one.
    pub fn change(&mut self, id: &str, set: &Fields) {
        let is_known = self.added.iter().any(|a| a == id) || self.entries.iter().any(|e| e.id == id);
        if (!is_known || self.gone.contains(id)) && !set.contains_key("Id") {
            return;
        }
        self.gone.remove(id);
        if !is_known {
            self.added.push(id.to_owned());
        }
        self.changes.entry(id.to_owned()).or_default().extend(set.clone());
    }

    pub fn remove(&mut self, id: &str) {
        self.changes.remove(id);
        self.added.retain(|a| a != id);
        self.gone.insert(id.to_owned());
    }

    fn draft(&mut self) -> io::Result<Option<Draft>> {
        if self.changes.is_empty() && self.gone.is_empty() {
            return Ok(None);
        }
        let mut old = Vec::new();
        match self.follow()? {
            Some(mut file) => {
                file.rewind()?;
                file.read_to_end(&mut old)?;
            }
            None => old = self.recovered.clone().unwrap_or_default(),
        }
        let mut new = Vec::with_capacity(old.len() + 64 * 1024);
        let mut entries = Vec::with_capacity(self.entries.len() + self.added.len());
        let known = self.entries.iter().map(|e| (&e.id, Some(e.place.clone())));
        for (id, place) in known.chain(self.added.iter().map(|id| (id, None))) {
            if self.gone.contains(id) {
                continue;
            }
            new.extend(if entries.is_empty() { &b"[\n"[..] } else { &b",\n"[..] });
            let start = new.len();
            let before = place.and_then(|place| old.get(place)).unwrap_or(b"{}");
            match self.changes.get(id) {
                None => new.extend_from_slice(before),
                Some(set) => {
                    let mut game: Fields = serde_json::from_slice(before)?;
                    game.extend(set.clone());
                    serde_json::to_writer(&mut new, &game)?;
                }
            }
            entries.push(Entry { id: id.clone(), place: start..new.len() });
        }
        new.extend(if entries.is_empty() { &b"[]"[..] } else { &b"\n]"[..] });
        Ok(Some(Draft { content: new, entries, changes: self.changes.clone(), gone: self.gone.clone() }))
    }

    /// Leaves only what has changed since the draft to the next save.
    fn settle(&mut self, draft: Draft, stamp: Stamp) {
        self.gone.retain(|id| !draft.gone.contains(id));
        self.changes.retain(|id, set| {
            if let Some(saved) = draft.changes.get(id) {
                set.retain(|name, value| saved.get(name) != Some(value));
            }
            !set.is_empty()
        });
        self.adopt(draft.entries, stamp);
    }
}

/// Writes what has changed. The library stays free to use while the disk works. Only one may save at a time.
pub fn save(library: &Mutex<Library>) -> io::Result<()> {
    let (file, draft) = {
        let mut library = library.lock().unwrap();
        let Some(draft) = library.draft()? else { return Ok(()) };
        (library.file.clone(), draft)
    };
    let stamp = file.save(&draft.content)?;
    library.lock().unwrap().settle(draft, stamp);
    Ok(())
}

/// Copies the listed fields of a game without looking into their values.
fn append_listed(into: &mut String, game: &str) {
    let fields: HashMap<&str, &RawValue> = serde_json::from_str(game).unwrap_or_default();
    into.push('{');
    let mut first = true;
    for name in LISTED {
        let Some(value) = fields.get(name).filter(|value| value.get() != "null") else { continue };
        if !std::mem::take(&mut first) {
            into.push(',');
        }
        into.push('"');
        into.push_str(name);
        into.push_str("\":");
        into.push_str(value.get());
    }
    into.push('}');
}

pub fn listed(set: &Fields) -> Fields {
    set.iter().filter(|(name, _)| LISTED.contains(&name.as_str())).map(|(n, v)| (n.clone(), v.clone())).collect()
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::*;
    use crate::file::test_folder;

    fn fields(value: Value) -> Fields {
        value.as_object().unwrap().clone()
    }

    fn save(library: &mut Library) {
        let shared = Mutex::new(std::mem::replace(library, Library::open(Path::new("")).0));
        super::save(&shared).unwrap();
        *library = shared.into_inner().unwrap();
    }

    #[test]
    fn changes_survive_a_restart_and_unknown_fields_stay() {
        let path = test_folder("changes").join("library.json");
        std::fs::write(&path, "\u{feff}[ {\"Id\":\"a\",\"Name\":\"Portal\",\"Future\":[1, 2]},\n {\"Id\":\"b\",\"Name\":\"Haste\"} ]").unwrap();
        let (mut library, outcome, listed) = Library::open(&path);
        assert_eq!(outcome, Outcome::Loaded);
        assert_eq!(listed, r#"[{"Id":"a","Name":"Portal"},{"Id":"b","Name":"Haste"}]"#);

        library.change("a", &fields(json!({ "IsFavorite": true })));
        library.change("c", &fields(json!({ "Id": "c", "Name": "Neu ß" })));
        library.remove("b");
        assert_eq!(library.game("a").unwrap()["IsFavorite"], true);
        assert!(library.game("b").is_none());
        save(&mut library);
        library.change("c", &fields(json!({ "Name": "Später" })));
        save(&mut library);

        let (mut library, outcome, listed) = Library::open(&path);
        assert_eq!(outcome, Outcome::Loaded);
        assert_eq!(library.game("a").unwrap()["Future"], json!([1, 2]));
        assert_eq!(library.game("c").unwrap()["Name"], "Später");
        assert_eq!(listed, r#"[{"Id":"a","Name":"Portal","IsFavorite":true},{"Id":"c","Name":"Später"}]"#);
    }

    #[test]
    fn a_damaged_library_is_set_aside_and_the_backup_returns() {
        let folder = test_folder("damaged");
        let path = folder.join("library.json");
        let (mut library, outcome, _) = Library::open(&path);
        assert_eq!(outcome, Outcome::Missing);
        for name in ["Eins", "Zwei"] {
            library.change("a", &fields(json!({ "Id": "a", "Name": name })));
            save(&mut library);
        }
        std::fs::write(&path, "[{\"Id\":\"a\"").unwrap();
        let (mut library, outcome, _) = Library::open(&path);
        assert_eq!(outcome, Outcome::Recovered);
        assert_eq!(library.game("a").unwrap()["Name"], "Eins");
        assert!(std::fs::read_dir(&folder).unwrap().flatten().any(|f| f.file_name().to_string_lossy().contains(".corrupt-")));

        std::fs::write(&path, "nichts").unwrap();
        std::fs::write(folder.join("library.json.bak"), "nichts").unwrap();
        assert_eq!(Library::open(&path).1, Outcome::Unreadable);
    }

    #[test]
    fn a_recovered_library_that_cannot_be_written_yet_keeps_its_games() {
        let folder = test_folder("unwritten");
        let path = folder.join("library.json");
        std::fs::write(&path, "nichts").unwrap();
        std::fs::write(folder.join("library.json.bak"), r#"[{"Id":"a","Name":"Portal"}]"#).unwrap();
        // A folder in the way of the new file stands in for a full disk.
        std::fs::create_dir(folder.join("library.json.tmp")).unwrap();
        let (mut library, outcome, _) = Library::open(&path);
        assert_eq!(outcome, Outcome::Recovered);
        assert_eq!(library.game("a").unwrap()["Name"], "Portal");

        std::fs::remove_dir(folder.join("library.json.tmp")).unwrap();
        library.change("a", &fields(json!({ "IsFavorite": true })));
        save(&mut library);
        assert_eq!(Library::open(&path).2, r#"[{"Id":"a","Name":"Portal","IsFavorite":true}]"#);
    }

    #[test]
    fn two_programs_can_write_the_same_library() {
        let path = test_folder("shared").join("library.json");
        let (mut first, ..) = Library::open(&path);
        for (id, name) in [("a", "Portal"), ("b", "Haste")] {
            first.change(id, &fields(json!({ "Id": id, "Name": name })));
        }
        save(&mut first);
        let (mut second, ..) = Library::open(&path);
        second.change("a", &fields(json!({ "Name": "Portal with a much longer name" })));
        second.change("c", &fields(json!({ "Id": "c", "Name": "Balatro" })));
        save(&mut second);

        assert_eq!(first.game("b").unwrap()["Name"], "Haste");
        first.change("b", &fields(json!({ "IsFavorite": true })));
        save(&mut first);

        let (_, outcome, listed) = Library::open(&path);
        assert_eq!(outcome, Outcome::Loaded);
        assert_eq!(
            listed,
            r#"[{"Id":"a","Name":"Portal with a much longer name"},{"Id":"b","Name":"Haste","IsFavorite":true},{"Id":"c","Name":"Balatro"}]"#
        );
    }

    #[test]
    fn a_game_that_is_gone_does_not_come_back_with_a_late_change() {
        let path = test_folder("gone").join("library.json");
        let (mut library, ..) = Library::open(&path);
        library.change("a", &fields(json!({ "Id": "a", "Name": "Portal" })));
        save(&mut library);
        library.remove("a");
        library.change("a", &fields(json!({ "LastPlayedUtc": "2026-12-24T18:00:00Z" })));
        library.change("never there", &fields(json!({ "IsFavorite": true })));
        save(&mut library);
        assert_eq!(Library::open(&path).2, "[]");

        library.change("a", &fields(json!({ "Id": "a", "Name": "Portal" })));
        save(&mut library);
        assert_eq!(Library::open(&path).2, r#"[{"Id":"a","Name":"Portal"}]"#);
    }
    #[test]
    fn what_changes_while_the_disk_works_is_saved_next() {
        let path = test_folder("meanwhile").join("library.json");
        let (mut library, ..) = Library::open(&path);
        for id in ["a", "b", "c"] {
            library.change(id, &fields(json!({ "Id": id, "Name": "Portal" })));
        }
        save(&mut library);
        library.change("a", &fields(json!({ "IsFavorite": true })));
        library.remove("b");
        library.change("d", &fields(json!({ "Id": "d", "Name": "Balatro" })));

        let draft = library.draft().unwrap().unwrap();
        library.change("a", &fields(json!({ "IsFavorite": false })));
        library.change("b", &fields(json!({ "Id": "b", "Name": "Back" })));
        library.change("c", &fields(json!({ "Name": "Haste" })));
        library.remove("d");
        let right = |library: &mut Library| {
            assert_eq!(library.game("a").unwrap()["IsFavorite"], false);
            assert_eq!(library.game("b").unwrap()["Name"], "Back");
            assert_eq!(library.game("c").unwrap()["Name"], "Haste");
            assert!(library.game("d").is_none());
        };
        let stamp = library.file.save(&draft.content).unwrap();
        right(&mut library);
        library.settle(draft, stamp);
        right(&mut library);
        save(&mut library);
        assert!(library.changes.is_empty() && library.added.is_empty() && library.gone.is_empty());
        right(&mut Library::open(&path).0);
    }
}
