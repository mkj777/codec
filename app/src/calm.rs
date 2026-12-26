use std::sync::mpsc::{Receiver, RecvTimeoutError};
use std::time::{Duration, Instant};

use windows::Win32::Foundation::FILETIME;
use windows::Win32::System::Threading::GetSystemTimes;
use windows::Win32::UI::Shell::{
    QUNS_BUSY, QUNS_PRESENTATION_MODE, QUNS_RUNNING_D3D_FULL_SCREEN, SHQueryUserNotificationState,
};

const PAUSE: Duration = Duration::from_secs(10);
const LATEST: Duration = Duration::from_secs(10 * 60);
const BUSY: f64 = 0.3;

/// Waits until the processor has little to do, as it has once Windows is done starting. A computer that is always
/// busy is waited for ten minutes, and something that fills the screen, like a game, until it ends.
/// False when a message came in the meantime.
pub fn wait<T: PartialEq>(stop: &Receiver<T>) -> bool {
    let begin = Instant::now();
    let mut before = processor_time();
    loop {
        if stop.recv_timeout(PAUSE) != Err(RecvTimeoutError::Timeout) {
            return false;
        }
        let now = processor_time();
        let load = 1.0 - (now.0 - before.0) as f64 / (now.1 - before.1).max(1) as f64;
        before = now;
        if (load < BUSY || begin.elapsed() > LATEST) && !is_screen_taken() {
            return true;
        }
    }
}

/// How long all processors together were idle, and how much time there was in all.
fn processor_time() -> (u64, u64) {
    let ticks = |time: FILETIME| (time.dwHighDateTime as u64) << 32 | time.dwLowDateTime as u64;
    let [mut idle, mut kernel, mut user] = [FILETIME::default(); 3];
    let _ = unsafe { GetSystemTimes(Some(&mut idle), Some(&mut kernel), Some(&mut user)) };
    // The kernel's share counts idling too.
    (ticks(idle), ticks(kernel) + ticks(user))
}

pub fn is_screen_taken() -> bool {
    let state = unsafe { SHQueryUserNotificationState() }.unwrap_or_default();
    [QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE].contains(&state)
}
