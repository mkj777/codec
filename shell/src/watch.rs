use std::fmt::Display;
use std::time::{Duration, Instant};

use crate::report::report;

/// How long the window may leave the player waiting before the log gets a line about it.
const LONG: Duration = Duration::from_millis(400);

/// Does a piece of the window's work and writes down when it kept the window from answering. The pieces lie in each
/// other, and the innermost one that is written down is the reason.
pub fn watch<T>(what: impl Display, work: impl FnOnce() -> T) -> T {
    let begin = Instant::now();
    let result = work();
    let took = begin.elapsed();
    if took > LONG {
        report("stall", format!("{what} took {} ms", took.as_millis()));
    }
    result
}
