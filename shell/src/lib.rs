//! Runs an HTML, CSS and TypeScript interface in a native window without a browser.

mod app;
mod frame;
mod page;
mod picture;
mod render;
mod report;
mod script;
mod tray;
mod video;

pub use app::{Closing, Config, Interface, Messenger, Place, Shell};
pub use frame::{is_running, reach_running, wait_for, window};
pub use render::prepare;
pub use report::{report, report_to};
pub use tray::wait_in_tray;
