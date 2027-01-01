use std::collections::{HashMap, VecDeque};
use std::fs::File;
use std::io::{Read, Seek, SeekFrom};
use std::path::Path;
use std::time::{Duration, Instant};

/// The name a chunk has at Steam: the SHA-1 of its content.
type Name = [u8; 20];

/// Before the chunks: a mark, four zeros, the id of the depot's manifest and a checksum.
const HEAD: u64 = 24;
/// The name of a chunk, and four bytes about what became of it.
const RECORD: usize = 24;
const PATCH: &[u8] = b"MO42";
const MANIFEST: u32 = 0x71f6_17d0;
/// The speed is that of the last seconds, because the chunks arrive in bursts.
const SPAN: Duration = Duration::from_secs(10);

/// An amount of data in bytes: as it is loaded, and as it lies in the files of the game afterwards. Steam's share of an
/// installation counts the second.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Amount {
    pub loaded: u64,
    pub placed: u64,
}

impl Amount {
    fn add(&mut self, other: Amount) {
        self.loaded += other.loaded;
        self.placed += other.placed;
    }
}

/// How far one depot of a game is.
struct Part {
    manifest: u64,
    /// The chunks that are still to come.
    missing: HashMap<Name, Amount>,
    read: u64,
    done: Amount,
}

/// How many bytes were loaded at which time.
#[derive(Default)]
struct Pace(VecDeque<(Instant, u64)>);

impl Pace {
    /// The bytes per second up to now.
    fn speed(&mut self, now: Instant, loaded: u64) -> u64 {
        self.0.push_back((now, loaded));
        while self.0.get(1).is_some_and(|(time, _)| now - *time >= SPAN) {
            self.0.pop_front();
        }
        let (time, before) = self.0[0];
        let seconds = (now - time).as_secs_f64();
        if seconds < 1.0 { 0 } else { (loaded.saturating_sub(before) as f64 / seconds) as u64 }
    }
}

/// How much Steam has loaded of the games on their way. Its own count in the app manifest stays at 0 until the end, but
/// beside the download it lists every chunk that has arrived, and its depot manifests know how large each one is.
#[derive(Default)]
pub struct Downloads(HashMap<u32, (HashMap<String, Part>, Pace)>);

impl Downloads {
    pub fn keep(&mut self, is_on_its_way: impl Fn(u32) -> bool) {
        self.0.retain(|id, _| is_on_its_way(*id));
    }

    /// What has arrived of a game in this library, and how many bytes are loaded per second.
    pub fn done(&mut self, steam: &Path, library: &Path, id: u32) -> (Amount, u64) {
        let (parts, pace) = self.0.entry(id).or_default();
        let start = format!("state_{id}_");
        for file in std::fs::read_dir(library.join("downloading")).into_iter().flatten().flatten() {
            let name = file.file_name().to_string_lossy().into_owned();
            if let Some(depot) = name.strip_prefix(&start).and_then(|rest| rest.strip_suffix(".patch")) {
                follow(parts, depot, &file.path(), &steam.join("depotcache"));
            }
        }
        // A depot that is complete may have lost its list already.
        let mut done = Amount::default();
        parts.values().for_each(|part| done.add(part.done));
        (done, pace.speed(Instant::now(), done.loaded))
    }
}

fn follow(parts: &mut HashMap<String, Part>, depot: &str, list: &Path, manifests: &Path) -> Option<()> {
    let mut file = File::open(list).ok()?;
    let mut head = [0; HEAD as usize];
    file.read_exact(&mut head).ok()?;
    let manifest = u64::from_le_bytes(head[8..16].try_into().ok()?);
    let length = file.metadata().ok()?.len();
    if !head.starts_with(PATCH) {
        return None;
    }
    if parts.get(depot).is_none_or(|part| part.manifest != manifest || part.read > length) {
        let missing = chunks(&std::fs::read(manifests.join(format!("{depot}_{manifest}.manifest"))).ok()?)?;
        parts.insert(depot.to_owned(), Part { manifest, missing, read: HEAD, done: Amount::default() });
    }
    let part = parts.get_mut(depot)?;
    let mut news = Vec::new();
    file.seek(SeekFrom::Start(part.read)).ok()?;
    file.read_to_end(&mut news).ok()?;
    for record in news.chunks_exact(RECORD) {
        part.read += RECORD as u64;
        part.done.add(part.missing.remove(&record[..20]).unwrap_or_default());
    }
    Some(())
}

/// The chunks in the manifest of a depot. It is a protocol buffer: files (1), in them chunks (6), in them the name (1),
/// the size (4) and the packed size (5). A chunk that several files share is loaded once and placed in each.
fn chunks(manifest: &[u8]) -> Option<HashMap<Name, Amount>> {
    let number = |at: usize| Some(u32::from_le_bytes(manifest.get(at..at + 4)?.try_into().ok()?));
    if number(0)? != MANIFEST {
        return None;
    }
    let mut found = HashMap::<Name, Amount>::new();
    for file in Message(manifest.get(8..8 + number(4)? as usize)?) {
        let (1, Field::Bytes(file)) = file else { continue };
        for chunk in Message(file) {
            let (6, Field::Bytes(chunk)) = chunk else { continue };
            let (mut name, mut size) = (None, Amount::default());
            for field in Message(chunk) {
                match field {
                    (1, Field::Bytes(bytes)) => name = bytes.try_into().ok(),
                    (4, Field::Number(number)) => size.placed = number,
                    (5, Field::Number(number)) => size.loaded = number,
                    _ => {}
                }
            }
            let known = found.entry(name?).or_default();
            known.loaded = size.loaded;
            known.placed += size.placed;
        }
    }
    Some(found)
}

enum Field<'a> {
    Number(u64),
    Bytes(&'a [u8]),
}

/// The fields of a protocol buffer, up to its end or to the first that makes no sense.
struct Message<'a>(&'a [u8]);

impl<'a> Message<'a> {
    fn number(&mut self) -> Option<u64> {
        let mut number = 0;
        for step in 0..10 {
            let (&byte, rest) = self.0.split_first()?;
            self.0 = rest;
            number |= u64::from(byte & 127) << (7 * step);
            if byte < 128 {
                return Some(number);
            }
        }
        None
    }

    fn take(&mut self, length: usize) -> Option<&'a [u8]> {
        let (taken, rest) = self.0.split_at_checked(length)?;
        self.0 = rest;
        Some(taken)
    }
}

impl<'a> Iterator for Message<'a> {
    type Item = (u64, Field<'a>);

    fn next(&mut self) -> Option<Self::Item> {
        let key = self.number()?;
        let field = match key & 7 {
            0 => Field::Number(self.number()?),
            1 => Field::Bytes(self.take(8)?),
            2 => {
                let length = self.number()?;
                Field::Bytes(self.take(length.try_into().ok()?)?)
            }
            5 => Field::Bytes(self.take(4)?),
            _ => return None,
        };
        Some((key >> 3, field))
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::file::test_folder;

    fn field(number: u8, bytes: &[u8]) -> Vec<u8> {
        [&[number << 3 | 2, bytes.len() as u8][..], bytes].concat()
    }

    #[test]
    fn us_041_the_chunks_that_arrived_are_added_up_over_all_depots() {
        let steam = test_folder("download");
        let library = steam.join("steamapps");
        std::fs::create_dir_all(library.join("downloading")).unwrap();
        std::fs::create_dir_all(steam.join("depotcache")).unwrap();
        // Packed sizes of 100 and 300 bytes, each twice as large in the files. The first is in two files.
        let chunk = |name: u8, size: [u8; 2], twice: [u8; 2]| field(6, &[field(1, &[name; 20]), vec![2 << 3 | 5, 9, 9, 9, 9, 4 << 3], twice.to_vec(), vec![5 << 3], size.to_vec()].concat());
        let one = field(1, &chunk(1, [0xe4, 0x00], [0xc8, 0x01]));
        let files = [one.clone(), one, field(1, &chunk(2, [0xac, 0x02], [0xd8, 0x04]))].concat();
        let amount = |loaded, placed| Amount { loaded, placed };
        let manifest = [&MANIFEST.to_le_bytes()[..], &(files.len() as u32).to_le_bytes(), &files, b"the rest"].concat();
        std::fs::write(steam.join("depotcache/621_77.manifest"), &manifest).unwrap();
        std::fs::write(steam.join("depotcache/622_78.manifest"), &manifest).unwrap();
        let list = |depot: u32, id: u64, names: &[u8]| {
            let records = names.iter().flat_map(|name| [&[*name; 20][..], &[4, 1, 0, 0]].concat());
            let content: Vec<u8> = [PATCH, &[0; 4], &id.to_le_bytes(), &[7; 8]].concat().into_iter().chain(records).collect();
            std::fs::write(library.join(format!("downloading/state_620_{depot}.patch")), content).unwrap();
        };
        let mut downloads = Downloads::default();
        assert_eq!(downloads.done(&steam, &library, 620).0, amount(0, 0));

        list(621, 77, &[1]);
        assert_eq!(downloads.done(&steam, &library, 620).0, amount(100, 400));
        list(621, 77, &[1, 1, 2, 9]);
        list(622, 78, &[2]);
        assert_eq!(downloads.done(&steam, &library, 620).0, amount(700, 1600));
        std::fs::remove_file(library.join("downloading/state_620_621.patch")).unwrap();
        list(623, 79, &[1]);
        assert_eq!(downloads.done(&steam, &library, 620).0, amount(700, 1600));

        downloads.keep(|id| id != 620);
        assert_eq!(downloads.done(&steam, &library, 620).0, amount(300, 600));
        assert!(chunks(&manifest[..40]).is_none());
    }

    #[test]
    fn us_041_the_speed_follows_the_last_seconds() {
        let (mut pace, begin) = (Pace::default(), Instant::now());
        let mut at = |seconds, loaded| pace.speed(begin + Duration::from_secs(seconds), loaded);
        assert_eq!(at(0, 5000), 0);
        assert_eq!(at(3, 5300), 100);
        assert_eq!(at(10, 7000), 200);
        assert_eq!(at(20, 7000), 0);
    }
}
