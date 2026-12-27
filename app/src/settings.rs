use std::path::Path;
use std::sync::{Arc, Mutex};

use crate::file::{Outcome, SafeFile, text};
use crate::library::Fields;

pub struct Settings {
    file: Arc<SafeFile>,
    values: Fields,
    changed: bool,
}

impl Settings {
    pub fn open(path: &Path) -> Self {
        let mut file = SafeFile::new(path.to_owned());
        let (outcome, content) = file.load(|content| serde_json::from_slice::<Fields>(content).is_ok());
        let values = content.and_then(|c| serde_json::from_slice(text(&c)).ok()).unwrap_or_default();
        Self { file: Arc::new(file), values, changed: outcome == Outcome::Recovered }
    }

    pub fn values(&self) -> &Fields {
        &self.values
    }

    pub fn text(&self, name: &str) -> Option<&str> {
        self.values.get(name)?.as_str().filter(|text| !text.is_empty())
    }

    pub fn is(&self, name: &str) -> bool {
        self.values.get(name).and_then(|v| v.as_bool()).unwrap_or(false)
    }

    pub fn change(&mut self, set: &Fields) {
        if set.iter().all(|(name, value)| self.values.get(name) == Some(value)) {
            return;
        }
        self.values.extend(set.clone());
        self.changed = true;
    }
}

/// Writes what has changed. The settings stay free to use while the disk works.
pub fn save(settings: &Mutex<Settings>) -> std::io::Result<()> {
    let (file, content) = {
        let mut settings = settings.lock().unwrap();
        if !std::mem::take(&mut settings.changed) {
            return Ok(());
        }
        (settings.file.clone(), serde_json::to_vec_pretty(&settings.values)?)
    };
    let saved = file.save(&content);
    if saved.is_err() {
        settings.lock().unwrap().changed = true;
    }
    saved.map(|_| ())
}
