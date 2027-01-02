use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;
use std::time::Duration;

use windows::Win32::Foundation::HANDLE;
use windows::Win32::Storage::FileSystem::{
    FILE_NOTIFY_CHANGE_DIR_NAME, FILE_NOTIFY_CHANGE_FILE_NAME, FILE_NOTIFY_CHANGE_LAST_WRITE, FindCloseChangeNotification,
    FindFirstChangeNotificationW,
};
use windows::Win32::System::Threading::{INFINITE, WaitForMultipleObjects};
use windows::core::PCWSTR;

/// How often to look whether a folder is back, on a drive that was unplugged for example.
pub const ABSENCE: Duration = Duration::from_secs(60);
/// Windows waits for no more at once.
const MOST: usize = 64;

/// Tells when something in one of the folders changes.
pub struct Bells(Vec<HANDLE>);

impl Bells {
    pub fn hang(folders: &[PathBuf]) -> Self {
        let bells = folders.iter().take(MOST).filter_map(|folder| {
            let path: Vec<u16> = folder.as_os_str().encode_wide().chain([0]).collect();
            let what = FILE_NOTIFY_CHANGE_FILE_NAME | FILE_NOTIFY_CHANGE_DIR_NAME | FILE_NOTIFY_CHANGE_LAST_WRITE;
            unsafe { FindFirstChangeNotificationW(PCWSTR(path.as_ptr()), false, what) }.ok()
        });
        Self(bells.collect())
    }

    /// In how many folders one hangs.
    pub fn count(&self) -> usize {
        self.0.len()
    }

    pub fn wait(&self, longest: Option<Duration>) {
        if self.0.is_empty() {
            return std::thread::sleep(longest.unwrap_or(ABSENCE));
        }
        unsafe { WaitForMultipleObjects(&self.0, false, longest.map_or(INFINITE, |time| time.as_millis() as u32)) };
    }
}

impl Drop for Bells {
    fn drop(&mut self) {
        for bell in &self.0 {
            let _ = unsafe { FindCloseChangeNotification(*bell) };
        }
    }
}
