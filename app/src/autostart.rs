use std::ffi::c_void;
use std::path::Path;

use windows::Win32::System::Registry::{
    HKEY_CURRENT_USER, REG_SZ, RRF_RT_REG_BINARY, RRF_RT_REG_SZ, RegDeleteKeyValueW, RegGetValueW, RegSetKeyValueW,
};
use windows::core::{HSTRING, PCWSTR, w};

const ENTRIES: PCWSTR = w!("Software\\Microsoft\\Windows\\CurrentVersion\\Run");
/// Where the Task Manager notes the entries that the player switched off there.
const VERDICTS: PCWSTR = w!("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\Run");

/// The entry that lets Windows start Sundown without a window. The registry alone knows whether it is on, since it can
/// be switched off outside of Sundown as well.
#[derive(Clone)]
pub struct Autostart {
    name: HSTRING,
    command: HSTRING,
}

impl Autostart {
    /// A data folder of its own gets an entry of its own.
    pub fn new(folder: Option<&Path>, instance: u32) -> Self {
        let program = std::env::current_exe().unwrap_or_default();
        let program = program.display();
        match folder {
            None => Self { name: "Sundown".into(), command: format!("\"{program}\" --background").into() },
            Some(folder) => Self {
                name: format!("Sundown {instance:08x}").into(),
                command: format!("\"{program}\" --background --data-dir \"{}\"", folder.display()).into(),
            },
        }
    }

    pub fn is_on(&self) -> bool {
        let mut verdict = [0u8; 12];
        let mut size = verdict.len() as u32;
        unsafe {
            let entry = RegGetValueW(HKEY_CURRENT_USER, ENTRIES, &self.name, RRF_RT_REG_SZ, None, None, None);
            let into = Some(verdict.as_mut_ptr() as *mut c_void);
            let _ = RegGetValueW(HKEY_CURRENT_USER, VERDICTS, &self.name, RRF_RT_REG_BINARY, None, into, Some(&mut size));
            // An odd first byte means switched off.
            entry.is_ok() && verdict[0] & 1 == 0
        }
    }

    pub fn set(&self, on: bool) {
        unsafe {
            let _ = RegDeleteKeyValueW(HKEY_CURRENT_USER, VERDICTS, &self.name);
            if on {
                let size = (self.command.len() as u32 + 1) * 2;
                let command = Some(self.command.as_ptr() as *const c_void);
                let written = RegSetKeyValueW(HKEY_CURRENT_USER, ENTRIES, &self.name, REG_SZ.0, command, size);
                if written.is_err() {
                    shell::report("autostart", format!("{written:?}"));
                }
            } else {
                let _ = RegDeleteKeyValueW(HKEY_CURRENT_USER, ENTRIES, &self.name);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use windows::Win32::System::Registry::REG_BINARY;

    use super::*;

    #[test]
    fn us_084_the_entry_follows_the_player_and_the_task_manager() {
        let autostart = Autostart::new(Some(Path::new("C:\\Sundown test")), std::process::id());
        assert!(!autostart.is_on());
        autostart.set(true);
        assert!(autostart.is_on());

        let off = [3u8, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8];
        let verdict = Some(off.as_ptr() as *const c_void);
        let written = unsafe { RegSetKeyValueW(HKEY_CURRENT_USER, VERDICTS, &autostart.name, REG_BINARY.0, verdict, 12) };
        assert!(written.is_ok() && !autostart.is_on());
        autostart.set(true);
        assert!(autostart.is_on());

        autostart.set(false);
        assert!(!autostart.is_on());
    }
}
