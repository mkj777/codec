//! How the mouse wheel moves what lies under the pointer: a turn starts softly, further turns add to it, and what is
//! left rolls out once the wheel stands still.

use std::time::{Duration, Instant};

use blitz_dom::{BaseDocument, CopyStyleGetters};
use blitz_traits::node_id::NodeId;
use blitz_traits::time::Timestamp;
use style::values::computed::Overflow;
use windows::Win32::UI::WindowsAndMessaging::{SPI_GETCLIENTAREAANIMATION, SPI_GETWHEELSCROLLLINES, SystemParametersInfoW};
use windows::core::BOOL;

/// Lines per notch when nobody has changed the setting in Windows.
const LINES: f64 = 3.0;
/// CSS pixels per notch, about half a row of covers.
const NOTCH: f64 = 180.0;
/// Touchpads and fine wheels send a notch in many small parts and follow the finger, as in browsers.
const FINE_NOTCH: f64 = 100.0;
/// A notch counts for more while this many pixels are still to go, up to the limit below, so that a flick reaches far.
const FLICK: f64 = 900.0;
const FLICK_LIMIT: f64 = 0.8;
/// The slowest speed, in CSS pixels per second. Without it the last pixels would crawl.
const SLOWEST: f64 = 30.0;
/// The first step, in seconds, so that something moves at once.
const FIRST: f64 = 1.0 / 60.0;
/// CSS pixels per second from which on things rush past, which takes several quick notches, and at which they no longer do.
const RUSH: [f64; 2] = [800.0, 150.0];

/// No finger turns a wheel the other way so soon after a notch.
const BOUNCE: Duration = Duration::from_millis(100);

/// How quickly a scroll picks up speed and how long it rolls out, in seconds.
#[derive(Clone, Copy)]
struct Weight {
    onset: f64,
    run_out: f64,
}

const WHEEL: Weight = Weight { onset: 0.05, run_out: 0.2 };
/// A touchpad sends its own run-out, so its steps are only joined together.
const FINE: Weight = Weight { onset: 0.0, run_out: 0.06 };

#[derive(Clone, Copy, PartialEq)]
enum Axis {
    Down,
    Across,
}

impl Axis {
    fn scroll(self, doc: &mut BaseDocument, scroller: NodeId, way: f64) {
        match self {
            Axis::Down => doc.scroll_node_by(scroller, 0.0, -way),
            Axis::Across => doc.scroll_node_by(scroller, -way, 0.0),
        };
    }
}

struct Glide {
    scroller: NodeId,
    axis: Axis,
    weight: Weight,
    /// The offset before rounding to whole pixels, and the one that the scroller was left at.
    exact: f64,
    left: f64,
    /// The way still to go, and the part of it that has not begun to count for the speed.
    rest: f64,
    held: f64,
    last: Option<Timestamp>,
}

impl Glide {
    fn new(scroller: NodeId, axis: Axis, at: f64) -> Self {
        Self { scroller, axis, weight: WHEEL, exact: at, left: at, rest: 0.0, held: 0.0, last: None }
    }

    /// Goes further, but not past the end that is `room` away. The speed stays as it is and changes only from there on.
    fn push(&mut self, way: f64, room: f64) {
        let speed = self.rest - self.held;
        self.rest = (self.rest + way).clamp(-room, room);
        self.held = (self.rest - speed).clamp(self.rest.min(0.0), self.rest.max(0.0));
    }

    /// Two weights in a row: the speed follows the way still to go with a delay of `onset`, and that way shrinks to
    /// a third in every `run_out`. Solved exactly, so it is the same movement at every refresh rate.
    fn advance(&mut self, seconds: f64) {
        let Weight { onset, run_out } = self.weight;
        let seconds = seconds.max(1e-4);
        let (begin, end) = ((-seconds / onset).exp(), (-seconds / run_out).exp());
        let late = self.held * onset / (run_out - onset);
        let rest = (self.rest + late) * end - late * begin;
        let least = SLOWEST * seconds;
        let rest = if rest * self.rest <= 0.0 || rest.abs() <= least { 0.0 } else { rest - least * rest.signum() };
        self.exact += self.rest - rest;
        self.rest = rest;
        self.held *= begin;
    }

    fn speed(&self) -> f64 {
        (self.rest - self.held).abs() / self.weight.run_out
    }
}

/// How Windows is set to scroll.
#[derive(Clone, Copy)]
pub struct Habit {
    lines_per_notch: f64,
    is_animated: bool,
}

impl Habit {
    pub fn of_windows() -> Self {
        Self { lines_per_notch: lines_per_notch(), is_animated: are_animations_on() }
    }
}

/// Keeps out the single notches the wrong way that many wheels report while they turn. Each would end the glide and pull back.
#[derive(Default)]
pub struct Steady {
    /// The last turn that counted, and one the other way that has to be followed by a second.
    last: Option<(f64, Instant)>,
    doubtful: Option<(f64, Instant)>,
}

impl Steady {
    /// How far a turn counts, or None as long as it may be a mistake of the wheel.
    pub fn take(&mut self, lines: f64, now: Instant) -> Option<f64> {
        let soon = |(_, at): &(f64, Instant)| now.duration_since(*at) < BOUNCE;
        let doubtful = self.doubtful.take().filter(soon).filter(|(held, _)| held * lines > 0.0);
        if doubtful.is_none() && self.last.as_ref().is_some_and(|last| last.0 * lines < 0.0 && soon(last)) {
            self.doubtful = Some((lines, now));
            return None;
        }
        self.last = Some((lines, now));
        Some(lines + doubtful.map_or(0.0, |(held, _)| held))
    }
}

#[derive(Default)]
pub struct Wheel {
    glide: Option<Glide>,
    is_rushing: bool,
}

impl Wheel {
    /// Takes a turn of the wheel, in lines as Windows counts them. Up is positive.
    pub fn turn(&mut self, doc: &mut BaseDocument, lines: f64, habit: Habit) {
        let fine = (lines / habit.lines_per_notch).fract() != 0.0;
        let way = -lines / LINES * if fine { FINE_NOTCH } else { NOTCH };
        let Some((scroller, axis, at, room)) = doc.get_hover_node_id().and_then(|node| scroller(doc, node, way)) else { return };
        if !habit.is_animated {
            self.stop();
            axis.scroll(doc, scroller, way);
            return;
        }
        let on = self.glide.take().filter(|glide| glide.scroller == scroller && glide.axis == axis && glide.left == at && glide.rest * way > 0.0);
        let mut glide = on.unwrap_or_else(|| Glide::new(scroller, axis, at));
        glide.weight = if fine { FINE } else { WHEEL };
        let flick = if fine { 0.0 } else { (glide.rest.abs() / FLICK).min(FLICK_LIMIT) };
        glide.push(way * (1.0 + flick), room);
        self.glide = Some(glide);
        doc.shell_provider.request_redraw();
    }

    /// Like a hand on a wheel that still turns.
    pub fn stop(&mut self) {
        self.glide = None;
    }

    /// Whether things pass too fast to react to the pointer.
    pub fn is_rushing(&self) -> bool {
        self.is_rushing
    }

    pub fn step(&mut self, doc: &mut BaseDocument, now: Timestamp) {
        self.go_on(doc, now);
        let speed = self.glide.as_ref().map_or(0.0, Glide::speed);
        self.is_rushing = speed > RUSH[self.is_rushing as usize];
    }

    fn go_on(&mut self, doc: &mut BaseDocument, now: Timestamp) {
        let Some(mut glide) = self.glide.take() else { return };
        // Whoever else scrolls, like the scroll bar or the keyboard, takes over.
        if offset(doc, glide.scroller, glide.axis) != Some(glide.left) {
            return;
        }
        glide.advance(glide.last.map_or(FIRST, |last| (now - last).as_secs_f64().min(0.05)));
        glide.last = Some(now);
        let scale = doc.viewport().scale_f64();
        let to = (glide.exact * scale).round() / scale;
        if to != glide.left {
            glide.axis.scroll(doc, glide.scroller, to - glide.left);
            glide.left = offset(doc, glide.scroller, glide.axis).unwrap_or(to);
        }
        if glide.rest != 0.0 {
            self.glide = Some(glide);
            doc.shell_provider.request_redraw();
        }
    }
}

fn offset(doc: &BaseDocument, scroller: NodeId, axis: Axis) -> Option<f64> {
    let at = doc.get_node(scroller)?.scroll_offset();
    Some(match axis {
        Axis::Down => at.y,
        Axis::Across => at.x,
    })
}

/// The closest scroller around a node that can still go this way, where it is and how far it can go. One that only
/// goes sideways moves to the right where others move down.
fn scroller(doc: &BaseDocument, around: NodeId, way: f64) -> Option<(NodeId, Axis, f64, f64)> {
    let mut next = Some(around);
    while let Some(node) = next.and_then(|id| doc.get_node(id)) {
        let scrolls = |overflow| matches!(overflow, Overflow::Scroll | Overflow::Auto);
        let found = node.primary_styles().and_then(|style| {
            let layout = node.final_layout();
            let (down, across) = (layout.scroll_height() as f64, layout.scroll_width() as f64);
            if scrolls(style.clone_overflow_y()) && down >= 0.5 {
                Some((Axis::Down, node.scroll_offset().y, down))
            } else {
                (scrolls(style.clone_overflow_x()) && across >= 0.5).then(|| (Axis::Across, node.scroll_offset().x, across))
            }
        });
        if let Some((axis, at, length)) = found {
            let room = if way < 0.0 { at } else { length - at };
            if room >= 0.5 {
                return Some((node.id, axis, at, room));
            }
        }
        next = node.parent;
    }
    None
}

fn lines_per_notch() -> f64 {
    let mut lines = LINES as u32;
    let _ = unsafe { SystemParametersInfoW(SPI_GETWHEELSCROLLLINES, 0, Some(&mut lines as *mut _ as _), Default::default()) };
    // Set to a whole page, which the window reports as the usual three lines.
    if lines == u32::MAX || lines == 0 { LINES } else { lines as f64 }
}

/// Whether Windows is set to show animations.
pub fn are_animations_on() -> bool {
    let mut on = BOOL(1);
    let _ = unsafe { SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, Some(&mut on as *mut _ as _), Default::default()) };
    on.as_bool()
}

#[cfg(test)]
mod tests {
    use blitz_dom::DocumentConfig;
    use blitz_html::HtmlDocument;
    use blitz_traits::shell::{ColorScheme, Viewport};

    use super::*;

    const HABIT: Habit = Habit { lines_per_notch: LINES, is_animated: true };

    /// How far a glide is after every frame until it rests, with a notch at each of the given times.
    fn ride(frames: f64, notches: &[f64]) -> Vec<f64> {
        let mut glide = Glide::new(NodeId::default(), Axis::Down, 0.0);
        let (mut way, mut time) = (Vec::new(), 0.0);
        let mut waiting = notches.iter().peekable();
        while waiting.peek().is_some() || glide.rest != 0.0 {
            while waiting.next_if(|at| **at < time + 1e-6).is_some() {
                glide.push(NOTCH, f64::MAX);
            }
            glide.advance(1.0 / frames);
            time += 1.0 / frames;
            way.push(glide.exact);
        }
        way
    }

    #[test]
    fn a_notch_starts_softly_and_rolls_out() {
        let way = ride(240.0, &[0.0]);
        let speed: Vec<_> = way.windows(2).map(|pair| (pair[1] - pair[0]) * 240.0).collect();
        let fastest = speed.iter().cloned().fold(0.0, f64::max);
        let peak = speed.iter().position(|s| *s == fastest).unwrap();
        assert!((way.last().unwrap() - NOTCH).abs() < 1e-6);
        assert!((10..30).contains(&peak), "fastest after {peak} frames");
        assert!(speed[..peak].is_sorted() && speed[peak..speed.len() - 1].iter().rev().is_sorted());
        assert!(speed[0] < fastest / 3.0 && speed[speed.len() - 2] < SLOWEST * 2.0);
        let seconds = way.len() as f64 / 240.0;
        assert!((0.5..0.9).contains(&seconds), "{seconds} s");
    }

    #[test]
    fn it_is_the_same_movement_at_every_refresh_rate() {
        let notches = [0.0, 0.1, 0.2];
        let fine = ride(480.0, &notches);
        for frames in [60.0, 120.0, 240.0] {
            let way = ride(frames, &notches);
            for (index, at) in way.iter().enumerate().step_by((frames / 60.0) as usize) {
                let same = fine.get(((index + 1) as f64 * 480.0 / frames) as usize - 1).unwrap_or(fine.last().unwrap());
                assert!((at - same).abs() < 2.0, "{frames} frames: {at} instead of {same}");
            }
        }
    }

    /// A list of thirty rows in a window of 300 pixels, with the pointer over it.
    fn list() -> (BaseDocument, NodeId) {
        let rows = "<div style=\"height:100px\"></div>".repeat(30);
        let html = format!("<body style=\"margin:0\"><div id=\"list\" style=\"height:300px;overflow-y:scroll\">{rows}</div></body>");
        let viewport = Some(Viewport::new(400, 300, 1.0, ColorScheme::Dark));
        let mut doc: BaseDocument = HtmlDocument::from_html(&html, DocumentConfig { viewport, ..Default::default() }).into();
        doc.resolve_frame(Timestamp::ZERO);
        doc.set_hover_to(100.0, 150.0);
        let list = doc.query_selector("#list").unwrap().unwrap();
        (doc, list)
    }

    /// Runs frames of 10 ms and returns the offset after them.
    fn run(wheel: &mut Wheel, doc: &mut BaseDocument, list: NodeId, frames: std::ops::Range<u64>) -> f64 {
        for frame in frames {
            let now = Timestamp::from_duration(Duration::from_millis(frame * 10));
            wheel.step(doc, now);
            doc.resolve_frame(now);
        }
        offset(doc, list, Axis::Down).unwrap()
    }

    #[test]
    fn us_111_a_single_notch_the_wrong_way_does_not_count() {
        let begun = Instant::now();
        let turn = |notches: &[(f64, u64)]| {
            let mut steady = Steady::default();
            notches.iter().map(|(lines, at)| steady.take(*lines, begun + Duration::from_millis(*at)).unwrap_or(0.0)).collect::<Vec<_>>()
        };
        assert_eq!(turn(&[(3.0, 0), (3.0, 40), (-3.0, 50), (3.0, 80), (-3.0, 90), (3.0, 120)]), [3.0, 3.0, 0.0, 3.0, 0.0, 3.0]);
        assert_eq!(turn(&[(3.0, 0), (-3.0, 60), (-3.0, 90), (-3.0, 120)]), [3.0, 0.0, -6.0, -3.0]);
        assert_eq!(turn(&[(3.0, 0), (-3.0, 150), (3.0, 300)]), [3.0, -3.0, 3.0]);
        assert_eq!(turn(&[(3.0, 0), (-3.0, 20), (-3.0, 400)]), [3.0, 0.0, -3.0]);
    }

    #[test]
    fn us_111_a_scroll_outlives_the_row_that_it_began_on() {
        let (mut doc, list) = list();
        let mut wheel = Wheel::default();
        wheel.turn(&mut doc, -LINES, HABIT);
        assert!(run(&mut wheel, &mut doc, list, 1..2) >= 1.0);
        let row = doc.get_hover_node_id().unwrap();
        doc.mutate().remove_and_drop_node(row);
        doc.resolve_frame(Timestamp::from_duration(Duration::from_millis(10)));
        assert_eq!(run(&mut wheel, &mut doc, list, 2..200), NOTCH);
    }

    #[test]
    fn us_111_it_lands_softly_at_the_end_and_turns_around_at_once() {
        let (mut doc, list) = list();
        let mut wheel = Wheel::default();
        for _ in 0..40 {
            wheel.turn(&mut doc, -LINES, HABIT);
        }
        let end = 30.0 * 100.0 - 300.0;
        let close = (1..400).map(|frame| run(&mut wheel, &mut doc, list, frame..frame + 1)).filter(|at| *at > end - 40.0).count();
        assert_eq!(offset(&doc, list, Axis::Down), Some(end));
        assert!(close > 10, "only {close} frames for the last 40 pixels");

        for _ in 0..3 {
            wheel.turn(&mut doc, LINES, HABIT);
        }
        let before = run(&mut wheel, &mut doc, list, 400..410);
        wheel.turn(&mut doc, -LINES, HABIT);
        assert!(run(&mut wheel, &mut doc, list, 410..411) >= before);
    }

    #[test]
    fn us_111_only_a_flick_makes_things_rush_past() {
        let (mut doc, list) = list();
        let mut wheel = Wheel::default();
        wheel.turn(&mut doc, -LINES, HABIT);
        assert!((1..200).all(|frame| {
            run(&mut wheel, &mut doc, list, frame..frame + 1);
            !wheel.is_rushing()
        }));
        for _ in 0..4 {
            wheel.turn(&mut doc, -LINES, HABIT);
        }
        run(&mut wheel, &mut doc, list, 200..210);
        assert!(wheel.is_rushing());
        run(&mut wheel, &mut doc, list, 210..400);
        assert!(!wheel.is_rushing());
    }

    #[test]
    fn us_111_without_animations_a_notch_goes_there_at_once() {
        let (mut doc, list) = list();
        let mut wheel = Wheel::default();
        wheel.turn(&mut doc, -LINES, Habit { is_animated: false, ..HABIT });
        assert_eq!(offset(&doc, list, Axis::Down), Some(NOTCH));
        assert_eq!(run(&mut wheel, &mut doc, list, 1..20), NOTCH);
    }

    #[test]
    fn us_111_the_lines_that_windows_is_set_to_count() {
        let (mut doc, list) = list();
        let mut wheel = Wheel::default();
        wheel.turn(&mut doc, -6.0, Habit { lines_per_notch: 6.0, ..HABIT });
        assert_eq!(run(&mut wheel, &mut doc, list, 1..200), NOTCH * 2.0);
        wheel.turn(&mut doc, 1.0, HABIT);
        assert_eq!(run(&mut wheel, &mut doc, list, 200..400), NOTCH * 2.0 - (FINE_NOTCH / LINES).round());
    }

    #[test]
    fn us_034_a_wheel_moves_what_only_goes_sideways() {
        let entries = "<div style=\"flex:none;width:100px;height:100px\"></div>".repeat(30);
        let html = format!("<body style=\"margin:0\"><div id=\"strip\" style=\"display:flex;width:400px;overflow-x:auto;overflow-y:hidden\">{entries}</div></body>");
        let viewport = Some(Viewport::new(400, 300, 1.0, ColorScheme::Dark));
        let mut doc: BaseDocument = HtmlDocument::from_html(&html, DocumentConfig { viewport, ..Default::default() }).into();
        doc.resolve_frame(Timestamp::ZERO);
        doc.set_hover_to(50.0, 50.0);
        let strip = doc.query_selector("#strip").unwrap().unwrap();
        let mut wheel = Wheel::default();
        let mut turn = |doc: &mut BaseDocument, lines: f64, from: u64| {
            wheel.turn(doc, lines, HABIT);
            for frame in from..from + 200 {
                let now = Timestamp::from_duration(Duration::from_millis(frame * 10));
                wheel.step(doc, now);
                doc.resolve_frame(now);
            }
            offset(doc, strip, Axis::Across).unwrap()
        };
        assert_eq!(turn(&mut doc, -LINES, 1), NOTCH);
        assert_eq!(turn(&mut doc, LINES, 201), 0.0);
        assert_eq!(turn(&mut doc, LINES, 401), 0.0);
    }

    #[test]
    fn us_111_a_press_or_another_scroll_ends_it() {
        let (mut doc, list) = list();
        let mut wheel = Wheel::default();
        wheel.turn(&mut doc, -LINES, HABIT);
        let pressed = run(&mut wheel, &mut doc, list, 1..8);
        wheel.stop();
        assert_eq!(run(&mut wheel, &mut doc, list, 8..30), pressed);

        wheel.turn(&mut doc, -LINES, HABIT);
        run(&mut wheel, &mut doc, list, 30..35);
        doc.scroll_node_by(list, 0.0, -500.0);
        let moved = offset(&doc, list, Axis::Down).unwrap();
        assert_eq!(run(&mut wheel, &mut doc, list, 35..60), moved);
    }
}
