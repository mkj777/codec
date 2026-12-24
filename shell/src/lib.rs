//! Runs an HTML, CSS and TypeScript interface in a native window without a browser.

mod app;
mod frame;
mod page;
mod picture;
mod render;
mod script;
mod video;

pub use app::{Closing, Config, Interface, Messenger, Place, Shell};
pub use frame::{reach_running, wait_for, window};
