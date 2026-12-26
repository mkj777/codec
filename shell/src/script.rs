use std::cell::{Cell, RefCell};
use std::collections::HashMap;
use std::rc::Rc;
use std::time::{Duration, Instant};

use blitz_dom::{BaseDocument, Document, DocumentMutator, EventHandler, LocalName, QualName, ScrollBehavior, ScrollLogicalPosition, ns};
use blitz_traits::events::{BlitzPointerEvent, DomEvent, DomEventData, EventState};
use blitz_traits::node_id::NodeId;
use keyboard_types::Modifiers;
use rquickjs::function::IntoArgs;
use rquickjs::{CatchResultExt, Context, Ctx, Function, Object, Persistent, Runtime, Value};

use windows::Win32::System::Threading::{GetCurrentProcess, SetProcessWorkingSetSize};

use crate::report::report;
use crate::watch::watch;
use crate::picture::{Picture, Pictures};
use crate::video::{Video, Videos};

pub type Invoke = Rc<dyn Fn(&str, &str) -> Option<String>>;

fn node(id: f64) -> NodeId {
    NodeId::from_u64(id as u64)
}

fn number(id: NodeId) -> f64 {
    id.as_u64() as f64
}

pub fn attribute(name: &str) -> QualName {
    QualName::new(None, ns!(), LocalName::from(name))
}

/// What the interface may ask of the native side.
struct Host {
    doc: Rc<RefCell<BaseDocument>>,
    pictures: Rc<Pictures>,
    videos: Rc<Videos>,
    invoke: Invoke,
    kept: Option<String>,
    listeners: RefCell<HashMap<String, i32>>,
    timers: RefCell<Vec<(Instant, u32)>>,
    frame_wanted: Cell<bool>,
    dirty: Cell<bool>,
    started: Instant,
}

impl Host {
    fn edit<R>(&self, change: impl FnOnce(&mut DocumentMutator<'_>) -> R) -> R {
        self.dirty.set(true);
        change(&mut self.doc.borrow_mut().mutate())
    }

    /// The document with up to date layout, as a browser guarantees when script reads a measurement.
    fn measured(&self) -> std::cell::RefMut<'_, BaseDocument> {
        let mut doc = self.doc.borrow_mut();
        if self.dirty.replace(false) {
            doc.resolve_at_frame_time();
        }
        doc
    }

    fn element(&self, tag: &str, svg: bool) -> f64 {
        let picture = tag == "img" && !svg;
        let namespace = if svg { ns!(svg) } else { ns!(html) };
        let name = QualName::new(None, namespace, LocalName::from(tag));
        let id = self.edit(|m| m.create_element(name, Vec::new()));
        if picture {
            let widget = Picture::new(self.pictures.clone(), id);
            self.doc.borrow_mut().set_custom_widget(id, Box::new(widget));
        } else if tag == "video" {
            let widget = Video::new(self.videos.clone(), id);
            self.doc.borrow_mut().set_custom_widget(id, Box::new(widget));
        }
        number(id)
    }

    fn insert(&self, parent: f64, child: f64, before: f64) {
        self.edit(|m| {
            if before == 0.0 {
                m.append_children(node(parent), &[node(child)]);
            } else {
                m.insert_nodes_before(node(before), &[node(child)]);
            }
        });
    }

    fn rect(&self, id: f64) -> Vec<f64> {
        let rect = self.measured().get_client_bounding_rect(node(id));
        rect.map_or(vec![0.0; 4], |r| vec![r.x, r.y, r.width, r.height])
    }

    fn scroller(&self, id: f64) -> Vec<f64> {
        let doc = self.measured();
        let Some(node) = doc.get_node(node(id)) else { return vec![0.0; 6] };
        let (offset, layout) = (node.scroll_offset(), node.final_layout());
        let width = (layout.size.width - layout.border.left - layout.border.right) as f64;
        let height = (layout.size.height - layout.border.top - layout.border.bottom) as f64;
        let (over_x, over_y) = (node.scroll_width() as f64, node.scroll_height() as f64);
        vec![offset.x, offset.y, width + over_x, height + over_y, width, height]
    }

    fn scroll_to(&self, id: f64, x: f64, y: f64, smooth: bool) {
        let behavior = if smooth { ScrollBehavior::Smooth } else { ScrollBehavior::Instant };
        self.measured().scroll_to(node(id), x, y, behavior);
    }

    fn focus(&self, id: f64) {
        let mut doc = self.measured();
        if id == 0.0 {
            doc.clear_focus();
        } else if doc.set_focus_to(node(id)) {
            doc.scroll_into_view(node(id), ScrollBehavior::Instant, ScrollLogicalPosition::Nearest, ScrollLogicalPosition::Nearest);
        }
    }

    fn listen(&self, kind: String, change: i32) {
        *self.listeners.borrow_mut().entry(kind).or_default() += change;
    }

    fn invoke(&self, name: &str, value: &str) -> Option<String> {
        match name {
            "window" => {}
            "kept" => return self.kept.clone(),
            _ => return watch(name, || (self.invoke)(name, value)),
        }
        let window = self.doc.borrow().shell_provider.clone();
        match value.trim_matches('"') {
            "minimize" => window.set_window_minimized(true),
            "maximize" => window.set_window_maximized(!window.is_window_maximized()),
            "close" => crate::frame::ask_to_close(),
            _ => {}
        }
        None
    }

    fn viewport(&self) -> Vec<f64> {
        let doc = self.doc.borrow();
        let viewport = doc.viewport();
        let scale = viewport.scale_f64();
        vec![viewport.window_size.0 as f64 / scale, viewport.window_size.1 as f64 / scale, scale]
    }
}

fn install<'js>(ctx: &Ctx<'js>, host: &Rc<Host>) -> rquickjs::Result<()> {
    let object = Object::new(ctx.clone())?;
    macro_rules! export {
        ($name:literal, |$h:ident $(, $arg:ident: $ty:ty)*| $body:expr) => {{
            let $h = host.clone();
            object.set($name, Function::new(ctx.clone(), move |$($arg: $ty),*| $body)?)?;
        }};
    }
    export!("element", |h, tag: String, svg: bool| h.element(&tag, svg));
    export!("text", |h, value: String| number(h.edit(|m| m.create_text_node(&value))));
    export!("setText", |h, id: f64, value: String| h.edit(|m| m.set_node_text(node(id), &value)));
    export!("setHtml", |h, id: f64, value: String| h.edit(|m| m.set_inner_html(node(id), &value)));
    export!("setAttribute", |h, id: f64, name: String, value: String| {
        h.edit(|m| m.set_attribute(node(id), attribute(&name), &value))
    });
    export!("dropAttribute", |h, id: f64, name: String| h.edit(|m| m.clear_attribute(node(id), attribute(&name))));
    export!("setStyle", |h, id: f64, name: String, value: String| {
        h.edit(|m| m.set_style_property(node(id), &name, &value))
    });
    export!("dropStyle", |h, id: f64, name: String| h.edit(|m| m.remove_style_property(node(id), &name)));
    export!("insert", |h, parent: f64, child: f64, before: f64| h.insert(parent, child, before));
    export!("remove", |h, id: f64| h.edit(|m| m.remove_node(node(id))));
    export!("drop", |h, id: f64| {
        h.edit(|m| m.remove_and_drop_node(node(id)));
        // What the graphics card holds for the element goes with the next frame.
        h.doc.borrow().shell_provider.request_redraw();
    });
    export!("video", |h, id: f64, action: String, value: f64| h.videos.control(node(id), &action, value));
    export!("rect", |h, id: f64| h.rect(id));
    export!("scroller", |h, id: f64| h.scroller(id));
    export!("scrollTo", |h, id: f64, x: f64, y: f64, smooth: bool| h.scroll_to(id, x, y, smooth));
    export!("focus", |h, id: f64| h.focus(id));
    export!("focused", |h| h.doc.borrow().get_focussed_node_id().map_or(0.0, number));
    export!("listen", |h, kind: String, change: i32| h.listen(kind, change));
    export!("observeResize", |h, id: f64, on: bool| {
        let mut doc = h.doc.borrow_mut();
        if on { doc.observe_resize(node(id)) } else { doc.unobserve_resize(node(id)) }
    });
    export!("viewport", |h| h.viewport());
    export!("setTitle", |h, title: String| h.doc.borrow().shell_provider.set_window_title(title));
    export!("timer", |h, id: u32, delay: f64| {
        h.timers.borrow_mut().push((Instant::now() + Duration::from_secs_f64(delay / 1000.0), id))
    });
    export!("requestFrame", |h| {
        h.frame_wanted.set(true);
        h.doc.borrow().shell_provider.request_redraw();
    });
    export!("now", |h| h.started.elapsed().as_secs_f64() * 1000.0);
    export!("log", |_h, level: i32, text: String| match level {
        0 => eprintln!("{text}"),
        _ => report("interface", text),
    });
    export!("invoke", |h, name: String, value: String| h.invoke(&name, &value));
    ctx.globals().set("__host", object)
}

fn describe<'js>(ctx: &Ctx<'js>, data: &DomEventData) -> rquickjs::Result<Object<'js>> {
    use DomEventData as E;
    let object = Object::new(ctx.clone())?;
    let modifiers = |mods: Modifiers| {
        object.set("ctrlKey", mods.contains(Modifiers::CONTROL))?;
        object.set("shiftKey", mods.contains(Modifiers::SHIFT))?;
        object.set("altKey", mods.contains(Modifiers::ALT))?;
        object.set("metaKey", mods.contains(Modifiers::META))
    };
    let pointer = |e: &BlitzPointerEvent| {
        object.set("clientX", e.coords.client_x)?;
        object.set("clientY", e.coords.client_y)?;
        object.set("pageX", e.coords.page_x)?;
        object.set("pageY", e.coords.page_y)?;
        object.set("button", e.button as u8)?;
        object.set("buttons", e.buttons.bits())?;
        object.set("pointerType", if e.is_mouse() { "mouse" } else { "touch" })?;
        modifiers(e.mods)
    };
    match data {
        E::PointerMove(e) | E::PointerDown(e) | E::PointerUp(e) | E::PointerCancel(e) => pointer(e)?,
        E::PointerEnter(e) | E::PointerLeave(e) | E::PointerOver(e) | E::PointerOut(e) => pointer(e)?,
        E::MouseMove(e) | E::MouseDown(e) | E::MouseUp(e) | E::MouseEnter(e) => pointer(e)?,
        E::MouseLeave(e) | E::MouseOver(e) | E::MouseOut(e) => pointer(e)?,
        E::Click(e) | E::AuxClick(e) | E::ContextMenu(e) | E::DoubleClick(e) => pointer(e)?,
        E::Wheel(e) => {
            let (x, y) = e.delta.to_pixels(100.0 / 3.0);
            object.set("deltaX", -x)?;
            object.set("deltaY", -y)?;
            object.set("clientX", e.coords.client_x)?;
            object.set("clientY", e.coords.client_y)?;
            modifiers(e.mods)?;
        }
        E::KeyDown(e) | E::KeyUp(e) | E::KeyPress(e) => {
            object.set("key", e.key.to_string())?;
            object.set("code", e.code.to_string())?;
            object.set("repeat", e.is_auto_repeating)?;
            object.set("isComposing", e.is_composing)?;
            modifiers(e.modifiers)?;
        }
        E::Input(e) | E::Change(e) => object.set("value", e.value.as_str())?,
        E::Resize(e) => {
            object.set("width", e.border_box_width)?;
            object.set("height", e.border_box_height)?;
        }
        _ => {}
    }
    Ok(object)
}

pub struct Script {
    dispatch: Persistent<Function<'static>>,
    timer: Persistent<Function<'static>>,
    frame: Persistent<Function<'static>>,
    host: Rc<Host>,
    context: Context,
    runtime: Runtime,
}

impl Script {
    pub fn new(
        doc: Rc<RefCell<BaseDocument>>,
        roots: [NodeId; 4],
        pictures: Rc<Pictures>,
        videos: Rc<Videos>,
        invoke: Invoke,
        kept: Option<String>,
    ) -> rquickjs::Result<Self> {
        let runtime = Runtime::new()?;
        let context = Context::full(&runtime)?;
        let host = Rc::new(Host {
            doc,
            pictures,
            videos,
            invoke,
            kept,
            listeners: RefCell::default(),
            timers: RefCell::default(),
            frame_wanted: Cell::new(false),
            dirty: Cell::new(true),
            started: Instant::now(),
        });
        let [dispatch, timer, frame] = context.with(|ctx| {
            install(&ctx, &host)?;
            let hooks: Object = ctx.eval(include_str!("dom.js")).catch(&ctx).map_err(|error| {
                report("interface", &error);
                rquickjs::Error::Exception
            })?;
            let [html, head, body, root] = roots.map(number);
            hooks.get::<_, Function>("adopt")?.call::<_, ()>((html, head, body, root))?;
            let hook = |name| hooks.get::<_, Function>(name).map(|f| Persistent::save(&ctx, f));
            rquickjs::Result::Ok([hook("dispatch")?, hook("timer")?, hook("frame")?])
        })?;
        Ok(Self { dispatch, timer, frame, host, context, runtime })
    }

    pub fn load(&self, source: &str) {
        self.context.with(|ctx| {
            if let Err(error) = ctx.eval::<(), _>(source).catch(&ctx) {
                report("interface", &error);
            }
        });
        self.settle();
    }

    fn call<A: for<'js> IntoArgs<'js>>(&self, function: &Persistent<Function<'static>>, args: A) {
        self.context.with(|ctx| {
            let result = function.clone().restore(&ctx).and_then(|f| f.call::<A, ()>(args));
            if let Err(error) = result.catch(&ctx) {
                report("interface", &error);
            }
        });
    }

    /// Runs what the last turn left in the queue, which is where Preact renders.
    pub fn settle(&self) {
        while self.runtime.is_job_pending() {
            if let Err(error) = self.context.with(|ctx| ctx.drain_jobs()) {
                report("interface", format!("{error:?}"));
            }
        }
    }

    /// What the interface wants handed to its next version when a live reload replaces it.
    pub fn keep(&self) -> Option<String> {
        self.context.with(|ctx| ctx.globals().get::<_, Function>("keep").ok()?.call(()).ok())
    }

    /// Frees what the interface no longer uses and hands unused memory back to Windows.
    pub fn rest(&self) {
        self.runtime.run_gc();
        unsafe {
            let _ = SetProcessWorkingSetSize(GetCurrentProcess(), usize::MAX, usize::MAX);
        }
    }

    pub fn listens(&self, kind: &str) -> bool {
        self.host.listeners.borrow().get(kind).is_some_and(|count| *count > 0)
    }

    fn dispatch(&self, id: f64, event: &DomEvent) -> bool {
        self.context.with(|ctx| {
            let result = describe(&ctx, &event.data).and_then(|data| {
                let dispatch = self.dispatch.clone().restore(&ctx)?;
                dispatch.call::<_, bool>((event.name(), id, event.bubbles, event.cancelable, data))
            });
            result.catch(&ctx).unwrap_or_else(|error| {
                report("interface", &error);
                true
            })
        })
    }

    /// Delivers an event that has no counterpart in the native document. An id of 0 is the window.
    pub fn emit(&self, kind: &str, id: Option<NodeId>, json: &str) {
        if !self.listens(kind) {
            return;
        }
        self.context.with(|ctx| {
            let result = ctx.json_parse(json).and_then(|data: Value| {
                let dispatch = self.dispatch.clone().restore(&ctx)?;
                dispatch.call::<_, bool>((kind, id.map_or(0.0, number), false, false, data))
            });
            if let Err(error) = result.catch(&ctx) {
                report("interface", &error);
            }
        });
        self.settle();
    }

    pub fn next_timer(&self) -> Option<Instant> {
        self.host.timers.borrow().iter().map(|(at, _)| *at).min()
    }

    pub fn run_timers(&self) -> bool {
        let now = Instant::now();
        let mut due = Vec::new();
        self.host.timers.borrow_mut().retain(|entry| {
            let ready = entry.0 <= now;
            if ready {
                due.push(*entry);
            }
            !ready
        });
        due.sort_unstable();
        for (_, id) in &due {
            self.call(&self.timer, (*id,));
            self.settle();
        }
        !due.is_empty()
    }

    pub fn run_frame(&self) {
        if self.host.frame_wanted.replace(false) {
            self.call(&self.frame, (self.host.started.elapsed().as_secs_f64() * 1000.0,));
            self.settle();
        }
    }
}

/// Hands native events to the interface, skipping the kinds nobody listens to.
pub struct Listeners(pub Rc<Script>);

impl EventHandler for Listeners {
    fn handle_event(&mut self, chain: &[NodeId], event: &mut DomEvent, doc: &mut dyn Document, state: &mut EventState) {
        let input = matches!(event.data, DomEventData::Input(_) | DomEventData::Change(_));
        if !input && !self.0.listens(event.name()) {
            return;
        }
        let target = {
            let doc = doc.inner();
            let is_element = |id: &&NodeId| doc.get_node(**id).is_some_and(|n| n.is_element() && !n.is_anonymous());
            chain.iter().find(is_element).copied()
        };
        if let Some(target) = target
            && !self.0.dispatch(number(target), event)
        {
            state.prevent_default();
        }
    }
}
