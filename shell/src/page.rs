use std::cell::RefCell;
use std::rc::Rc;
use std::sync::Arc;
use std::task::{Context as TaskContext, Waker};

use blitz_dom::{BaseDocument, DocGuard, DocGuardMut, Document, DocumentConfig, EventDriver, FontContext};
use blitz_html::{HtmlDocument, HtmlProvider};
use blitz_traits::events::{BlitzWheelSource, UiEvent, UiEventData};
use blitz_traits::node_id::NodeId;
use blitz_traits::shell::Viewport;
use blitz_traits::time::Timestamp;

use crate::picture::Pictures;
use crate::video::Videos;
use crate::script::{Invoke, Listeners, Script};

pub const WHEEL_NOTCH: f64 = 100.0;
const GLIDE_SECONDS: f64 = 0.06;

/// A wheel movement that is still being carried out.
struct Glide {
    node: NodeId,
    rest: f64,
    last: Option<Timestamp>,
}

pub struct Page {
    doc: Rc<RefCell<BaseDocument>>,
    pub script: Rc<Script>,
    pub pictures: Rc<Pictures>,
    glide: Option<Glide>,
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
        Self { doc, script: Rc::new(runner), pictures, glide: None }
    }

    pub fn document(&self) -> &Rc<RefCell<BaseDocument>> {
        &self.doc
    }

    /// Announces pictures that finished decoding since the last call.
    pub fn deliver_pictures(&mut self) {
        for (id, json) in self.pictures.collect() {
            if self.doc.borrow().get_node(id).is_some() {
                self.script.emit("load", Some(id), &json);
            }
        }
    }

    fn step_glide(&mut self, now: Timestamp) {
        let Some(glide) = &mut self.glide else { return };
        let mut doc = self.doc.borrow_mut();
        let scale = doc.viewport().scale_f64();
        let elapsed = glide.last.map_or(1.0 / 120.0, |last| (now - last).as_secs_f64().min(0.05));
        glide.last = Some(now);
        let wanted = glide.rest * (1.0 - (-elapsed / GLIDE_SECONDS).exp());
        let pixels = (wanted * scale).round();
        let pixels = if pixels == 0.0 { glide.rest.signum() } else { pixels };
        let step = if (glide.rest * scale).abs() <= 1.0 { glide.rest } else { pixels / scale };
        glide.rest -= step;
        let moved = doc.get_node(glide.node).is_some() && doc.scroll_node_by_has_changed(glide.node, 0.0, step);
        if !moved || (glide.rest * scale).abs() < 0.5 {
            self.glide = None;
        } else {
            doc.shell_provider.request_redraw();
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
        if let UiEventData::Wheel(wheel) = &event.data
            && matches!(wheel.source, BlitzWheelSource::Wheel | BlitzWheelSource::Unknown)
        {
            let (_, y) = wheel.delta.to_pixels(WHEEL_NOTCH);
            let doc = self.doc.borrow();
            if let Some(node) = doc.get_hover_node_id() {
                let rest = self.glide.as_ref().filter(|g| g.node == node && g.rest * y > 0.0);
                let (rest, last) = rest.map_or((0.0, None), |g| (g.rest, g.last));
                self.glide = Some(Glide { node, rest: rest + y, last });
                doc.shell_provider.request_redraw();
            }
            return;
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
        self.step_glide(now);
        self.script.run_frame();
        self.doc.borrow_mut().resolve_frame(now);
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
