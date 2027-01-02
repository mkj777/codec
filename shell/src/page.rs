use std::cell::RefCell;
use std::rc::Rc;
use std::sync::Arc;
use std::task::{Context as TaskContext, Waker};
use std::time::Instant;

use blitz_dom::{BaseDocument, DocGuard, DocGuardMut, Document, DocumentConfig, EventDriver, FontContext};
use blitz_html::{HtmlDocument, HtmlProvider};
use blitz_traits::events::{BlitzWheelSource, UiEvent, UiEventData};
use blitz_traits::shell::Viewport;
use blitz_traits::time::Timestamp;

use crate::glide::{Habit, Steady, Wheel};
use crate::picture::Pictures;
use crate::video::Videos;
use crate::script::{Invoke, Listeners, Script, attribute};
use crate::watch::watch;

pub struct Page {
    doc: Rc<RefCell<BaseDocument>>,
    pub script: Rc<Script>,
    pub pictures: Rc<Pictures>,
    wheel: Wheel,
    steady: Steady,
    was_rushing: bool,
}

impl Page {
    pub fn new(
        script: &str,
        style: &str,
        viewport: Viewport,
        fonts: FontContext,
        pictures: Rc<Pictures>,
        videos: Rc<Videos>,
        invoke: Invoke,
        kept: Option<String>,
    ) -> Self {
        let html = format!(
            "<!doctype html><html><head><style>{style}</style></head><body><div id=\"root\"></div></body></html>"
        );
        let config = DocumentConfig {
            viewport: Some(viewport),
            font_ctx: Some(fonts),
            html_parser_provider: Some(Arc::new(HtmlProvider)),
            ..Default::default()
        };
        let doc: BaseDocument = HtmlDocument::from_html(&html, config).into();
        let find = |selector: &str| doc.query_selector(selector).ok().flatten().unwrap();
        let roots = [find("html"), find("head"), find("body"), find("#root")];
        let doc = Rc::new(RefCell::new(doc));
        let runner = Script::new(doc.clone(), roots, pictures.clone(), videos, invoke, kept).unwrap();
        runner.load(script);
        Self { doc, script: Rc::new(runner), pictures, wheel: Wheel::default(), steady: Steady::default(), was_rushing: false }
    }

    pub fn document(&self) -> &Rc<RefCell<BaseDocument>> {
        &self.doc
    }

    /// Lets the styles keep still what rushes past under the pointer.
    fn show_rush(&mut self) {
        let mut doc = self.doc.borrow_mut();
        let (root, name) = (doc.root_element().id, attribute("data-rushing"));
        match (self.wheel.is_rushing(), std::mem::replace(&mut self.was_rushing, self.wheel.is_rushing())) {
            (true, false) => doc.mutate().set_attribute(root, name, ""),
            (false, true) => doc.mutate().clear_attribute(root, name),
            _ => {}
        }
    }

    /// Announces pictures that finished decoding since the last call.
    pub fn deliver_pictures(&mut self) {
        for (id, json) in self.pictures.collect() {
            if self.doc.borrow().get_node(id).is_some() {
                self.script.emit("load", Some(id), &json);
            }
        }
    }
}

impl Document for Page {
    fn inner(&self) -> DocGuard<'_> {
        DocGuard::RefCell(self.doc.borrow())
    }

    fn inner_mut(&mut self) -> DocGuardMut<'_> {
        DocGuardMut::RefCell(self.doc.borrow_mut())
    }

    fn handle_ui_event(&mut self, event: UiEvent) {
        match &event.data {
            UiEventData::Wheel(wheel) if matches!(wheel.source, BlitzWheelSource::Wheel | BlitzWheelSource::Unknown) => {
                let (across, lines) = wheel.delta.to_pixels(1.0);
                // The glide only goes up and down; a turn to the side is left to the usual scrolling.
                if across == 0.0 {
                    if let Some(lines) = self.steady.take(lines, Instant::now()) {
                        self.wheel.turn(&mut self.doc.borrow_mut(), lines, Habit::of_windows());
                    }
                    return;
                }
            }
            UiEventData::PointerDown(_) => self.wheel.stop(),
            _ => {}
        }
        let listeners = Listeners(self.script.clone());
        EventDriver::new(self, listeners).handle_ui_event(event);
        self.script.settle();
    }

    fn poll(&mut self, _: Option<TaskContext>) -> bool {
        let pending = self.doc.borrow().has_pending_events();
        if pending {
            let listeners = Listeners(self.script.clone());
            EventDriver::new(self, listeners).flush_pending_events();
        }
        self.script.settle();
        pending
    }

    fn resolve_and_settle(&mut self, now: Timestamp, waker: Option<&Waker>) {
        const PASSES: usize = 3;
        self.wheel.step(&mut self.doc.borrow_mut(), now);
        self.show_rush();
        watch("script of a frame", || self.script.run_frame());
        watch("layout", || self.doc.borrow_mut().resolve_frame(now));
        for _ in 0..PASSES {
            if !self.poll(None) {
                return;
            }
            self.doc.borrow_mut().resolve_at_frame_time();
        }
        if let Some(waker) = waker
            && self.doc.borrow().has_pending_events()
        {
            waker.wake_by_ref();
        }
    }
}
