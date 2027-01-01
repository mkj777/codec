//! Runs an HTML, CSS and TypeScript interface in a native window without a browser.

mod app;
mod frame;
mod glide;
mod page;
mod picture;
mod render;
mod report;
mod script;
mod tray;
mod video;
mod watch;

pub use app::{Closing, Config, Interface, Messenger, Place, Shell};
pub use frame::{claim, remove_icon, wait_for, window};
pub use glide::are_animations_on;
pub use render::prepare;
pub use report::{report, report_to};
pub use tray::wait_in_tray;
