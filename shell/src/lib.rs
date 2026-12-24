//! Runs an HTML, CSS and TypeScript interface in a native window without a browser.

mod app;
mod frame;
mod page;
mod picture;
mod render;
mod script;

pub use app::{Config, Interface, run};
