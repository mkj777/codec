use std::path::Path;

use crate::file::{Outcome, SafeFile, text};
use crate::library::Fields;

pub struct Settings {
    file: SafeFile,
    values: Fields,
}

impl Settings {
    pub fn open(path: &Path) -> Self {
        let mut file = SafeFile::new(path.to_owned());
        let (outcome, content) = file.load(|content| serde_json::from_slice::<Fields>(content).is_ok());
        let values = content.and_then(|c| serde_json::from_slice(text(&c)).ok()).unwrap_or_default();
        let settings = Self { file, values };
        if outcome == Outcome::Recovered {
            settings.save();
        }
        settings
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
        self.save();
    }

    fn save(&self) {
        let content = serde_json::to_vec_pretty(&self.values).unwrap_or_default();
        if let Err(error) = self.file.save(&content) {
            shell::report("settings", error);
        }
    }
}
