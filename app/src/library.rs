use std::collections::{HashMap, HashSet};
use std::fs::File;
use std::io::{Read, Seek, SeekFrom};
use std::ops::Range;
use std::path::Path;

use serde::Deserialize;
use serde_json::value::RawValue;
use serde_json::{Map, Value};

use crate::file::{Outcome, SafeFile, text};

pub type Fields = Map<String, Value>;

/// What the shelf and the rail need of every game. Everything else is read when a game's page opens.
const LISTED: [&str; 14] = [
    "Id", "Name", "ImportedFrom", "IsInstalled", "IsSteamOwned", "IsFavorite", "IsHidden", "IsFullyImported",
    "LibCapsuleCache", "LibIconCache", "LastPlayedUtc", "DateAdded", "FolderSize", "Executable",
];

struct Entry {
    id: String,
    place: Range<usize>,
}

/// The player's games. They stay on disk; in memory is only where each one lies and what is not saved yet.
pub struct Library {
    file: SafeFile,
    entries: Vec<Entry>,
    changes: HashMap<String, Fields>,
    added: Vec<String>,
    gone: HashSet<String>,
}

#[derive(Deserialize)]
#[serde(rename_all = "PascalCase")]
struct Identity {
    id: String,
}

impl Library {
    /// Opens the library and returns the listed fields of its games as a JSON array.
    pub fn open(path: &Path) -> (Self, Outcome, String) {
        let mut file = SafeFile::new(path.to_owned());
        let (outcome, content) = file.load(|content| serde_json::from_slice::<Vec<&RawValue>>(content).is_ok());
        let content = content.unwrap_or_default();
        if outcome == Outcome::Recovered {
            let _ = file.save(&content);
        }
        let start = content.len() - text(&content).len();
        let games: Vec<&RawValue> = serde_json::from_slice(text(&content)).unwrap_or_default();
        let base = text(&content).as_ptr() as usize;
        let mut entries = Vec::with_capacity(games.len());
        let mut listed = String::from("[");
        for game in games {
            let source = game.get();
            let Ok(Identity { id }) = serde_json::from_str(source) else { continue };
            let place = start + source.as_ptr() as usize - base;
            entries.push(Entry { id, place: place..place + source.len() });
            if listed.len() > 1 {
                listed.push(',');
            }
            append_listed(&mut listed, source);
        }
        listed.push(']');
        let library = Self { file, entries, changes: HashMap::new(), added: Vec::new(), gone: HashSet::new() };
        (library, outcome, listed)
    }

    pub fn game(&self, id: &str) -> Option<Fields> {
        let mut game = Fields::new();
        if let Some(entry) = self.entries.iter().find(|e| e.id == id) {
            let mut file = File::open(&self.file.path).ok()?;
            file.seek(SeekFrom::Start(entry.place.start as u64)).ok()?;
            let mut content = vec![0; entry.place.len()];
            file.read_exact(&mut content).ok()?;
            game = serde_json::from_slice(&content).ok()?;
        }
        game.extend(self.changes.get(id).cloned().unwrap_or_default());
        (!game.is_empty() && !self.gone.contains(id)).then_some(game)
    }

    pub fn change(&mut self, id: &str, set: &Fields) {
        self.gone.remove(id);
        if !self.added.iter().any(|a| a == id) && !self.entries.iter().any(|e| e.id == id) {
            self.added.push(id.to_owned());
        }
        self.changes.entry(id.to_owned()).or_default().extend(set.clone());
    }

    pub fn remove(&mut self, id: &str) {
        self.changes.remove(id);
        self.added.retain(|a| a != id);
        self.gone.insert(id.to_owned());
    }

    pub fn save(&mut self) -> std::io::Result<()> {
        if self.changes.is_empty() && self.gone.is_empty() {
            return Ok(());
        }
        let old = if self.entries.is_empty() { Vec::new() } else { std::fs::read(&self.file.path)? };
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
        self.file.save(&new)?;
        self.entries = entries;
        self.changes = HashMap::new();
        self.added = Vec::new();
        self.gone = HashSet::new();
        Ok(())
    }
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
    use super::*;
    use serde_json::json;

    fn fields(value: Value) -> Fields {
        value.as_object().unwrap().clone()
    }

    fn folder(name: &str) -> std::path::PathBuf {
        let folder = std::env::temp_dir().join(format!("codec-test-{}-{name}", std::process::id()));
        let _ = std::fs::remove_dir_all(&folder);
        std::fs::create_dir_all(&folder).unwrap();
        folder
    }

    #[test]
    fn changes_survive_a_restart_and_unknown_fields_stay() {
        let path = folder("changes").join("library.json");
        std::fs::write(&path, "\u{feff}[ {\"Id\":\"a\",\"Name\":\"Portal\",\"Future\":[1, 2]},\n {\"Id\":\"b\",\"Name\":\"Haste\"} ]").unwrap();
        let (mut library, outcome, listed) = Library::open(&path);
        assert_eq!(outcome, Outcome::Loaded);
        assert_eq!(listed, r#"[{"Id":"a","Name":"Portal"},{"Id":"b","Name":"Haste"}]"#);

        library.change("a", &fields(json!({ "IsFavorite": true })));
        library.change("c", &fields(json!({ "Id": "c", "Name": "Neu ß" })));
        library.remove("b");
        assert_eq!(library.game("a").unwrap()["IsFavorite"], true);
        assert!(library.game("b").is_none());
        library.save().unwrap();
        library.change("c", &fields(json!({ "Name": "Später" })));
        library.save().unwrap();

        let (library, outcome, listed) = Library::open(&path);
        assert_eq!(outcome, Outcome::Loaded);
        assert_eq!(library.game("a").unwrap()["Future"], json!([1, 2]));
        assert_eq!(library.game("c").unwrap()["Name"], "Später");
        assert_eq!(listed, r#"[{"Id":"a","Name":"Portal","IsFavorite":true},{"Id":"c","Name":"Später"}]"#);
    }

    #[test]
    fn a_damaged_library_is_set_aside_and_the_backup_returns() {
        let folder = folder("damaged");
        let path = folder.join("library.json");
        let (mut library, outcome, _) = Library::open(&path);
        assert_eq!(outcome, Outcome::Missing);
        for name in ["Eins", "Zwei"] {
            library.change("a", &fields(json!({ "Id": "a", "Name": name })));
            library.save().unwrap();
        }
        std::fs::write(&path, "[{\"Id\":\"a\"").unwrap();
        let (library, outcome, _) = Library::open(&path);
        assert_eq!(outcome, Outcome::Recovered);
        assert_eq!(library.game("a").unwrap()["Name"], "Eins");
        assert!(std::fs::read_dir(&folder).unwrap().flatten().any(|f| f.file_name().to_string_lossy().contains(".corrupt-")));

        std::fs::write(&path, "nichts").unwrap();
        std::fs::write(folder.join("library.json.bak"), "nichts").unwrap();
        assert_eq!(Library::open(&path).1, Outcome::Unreadable);
    }
}
