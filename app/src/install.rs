use std::collections::VecDeque;
use std::time::{Duration, Instant};

use serde::Serialize;

/// The speed is that of the last seconds, because the data arrives in bursts.
const SPAN: Duration = Duration::from_secs(10);

/// A launcher that starts, installs and uninstalls its games when Sundown asks for it.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum Launcher {
    Steam,
    Epic,
    BattleNet,
}

impl Launcher {
    /// As the player knows it.
    pub fn name(self) -> &'static str {
        match self {
            Self::Steam => "Steam",
            Self::Epic => "Epic Games",
            Self::BattleNet => "Battle.net",
        }
    }

    /// The programs that draw its windows.
    pub fn programs(self) -> &'static [&'static str] {
        match self {
            Self::Steam => &["steam.exe", "steamwebhelper.exe"],
            Self::Epic => &["EpicGamesLauncher.exe"],
            Self::BattleNet => &["Battle.net.exe", "Blizzard Uninstaller.exe"],
        }
    }

    /// The title of its main window.
    pub fn window(self) -> &'static str {
        match self {
            Self::Steam => "Steam",
            Self::Epic => "Epic Games Launcher",
            Self::BattleNet => "Battle.net",
        }
    }

    /// The class of that window, where others have the same title.
    pub fn class(self) -> Option<&'static str> {
        match self {
            Self::Steam | Self::Epic => None,
            Self::BattleNet => Some("Chrome_WidgetWin_0"),
        }
    }

    /// Whether closing its main window is known to leave it running in the notification area.
    pub fn rests_when_closed(self) -> bool {
        match self {
            Self::Steam => true,
            Self::Epic => false,
            Self::BattleNet => crate::battlenet::rests_when_closed(),
        }
    }
}

/// A game on its way, by the id it has at its launcher: how many bytes of it are there, and which share of it is
/// installed, from 0 to 1. `total` is 0 until the launcher knows it.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct Install {
    pub launcher: Launcher,
    pub id: String,
    pub done: u64,
    pub total: u64,
    pub share: f64,
    /// Bytes per second.
    pub speed: u64,
}

/// What the watch over a launcher has to say.
#[derive(Debug, PartialEq)]
pub enum News {
    /// A game was installed or removed.
    Changed,
    /// All games that this launcher is installing now.
    Installing(Vec<Install>),
}

pub type Tell = Box<dyn Fn(News) + Send>;

/// How many bytes were there at which time.
#[derive(Default)]
pub struct Pace(VecDeque<(Instant, u64)>);

impl Pace {
    /// The bytes per second up to now.
    pub fn speed(&mut self, now: Instant, done: u64) -> u64 {
        self.0.push_back((now, done));
        while self.0.get(1).is_some_and(|(time, _)| now - *time >= SPAN) {
            self.0.pop_front();
        }
        let (time, before) = self.0[0];
        let seconds = (now - time).as_secs_f64();
        if seconds < 1.0 { 0 } else { (done.saturating_sub(before) as f64 / seconds) as u64 }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn us_041_the_speed_follows_the_last_seconds() {
        let (mut pace, begin) = (Pace::default(), Instant::now());
        let mut at = |seconds, done| pace.speed(begin + Duration::from_secs(seconds), done);
        assert_eq!(at(0, 5000), 0);
        assert_eq!(at(3, 5300), 100);
        assert_eq!(at(10, 7000), 200);
        assert_eq!(at(20, 7000), 0);
    }
}
