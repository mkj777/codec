use std::path::PathBuf;
use std::rc::Rc;
use std::sync::Arc;
use std::sync::mpsc::Receiver;
use std::time::{Duration, Instant, SystemTime};

use blitz_dom::FontContext;
use blitz_traits::shell::{ColorScheme, Viewport};
use blitz_shell::{
    BlitzApplication, BlitzShellEvent, BlitzShellProvider, BlitzShellProxy, WindowConfig, create_default_event_loop,
};
use parley::fontique::{Blob, Collection, CollectionOptions, SourceCache};
use peniko::Color;
use raw_window_handle::{HasWindowHandle, RawWindowHandle};
use windows::Win32::Foundation::{FILETIME, HWND, WAIT_OBJECT_0};
use windows::Win32::Storage::FileSystem::{
    FILE_NOTIFY_CHANGE_LAST_WRITE, FindFirstChangeNotificationW, FindNextChangeNotification,
};
use windows::Win32::System::SystemInformation::GetSystemTimePreciseAsFileTime;
use windows::Win32::System::Threading::{GetCurrentProcess, GetProcessTimes, INFINITE, WaitForSingleObject};
use windows::Win32::UI::HiDpi::GetDpiForSystem;
use windows::core::HSTRING;
use winit::application::ApplicationHandler;
use winit::event::{ButtonSource, ElementState, MouseButton, WindowEvent};
use winit::event_loop::{ActiveEventLoop, ControlFlow, EventLoop};
use winit::window::{WindowAttributes, WindowId};

use crate::frame::Frame;
use crate::page::Page;
use crate::picture::{Pictures, PicturesReady};
use crate::video::{FrameReady, Videos};
use crate::render::{D2dWindowRenderer, DRAWN};
use crate::report::report;
use crate::script::Invoke;
use crate::watch::watch;

pub enum Interface {
    Built { script: &'static str, style: &'static str },
    /// Reads `app.js` and `app.css` from a folder and follows their changes.
    Folder(PathBuf),
}

/// Where the window lies: its corner in physical pixels and the size of its content in logical ones.
#[derive(Clone, Copy, Debug)]
pub struct Place {
    pub x: i32,
    pub y: i32,
    pub width: f64,
    pub height: f64,
    pub maximized: bool,
}

pub enum Closing {
    Quit,
    /// Leaves the app running behind its icon in the notification area.
    Hide,
    Stay,
}

pub struct Config {
    pub title: &'static str,
    /// Tells this app from others that ask whether it already runs.
    pub instance: u32,
    pub size: (f64, f64),
    pub min_size: (f64, f64),
    pub place: Option<Place>,
    pub background: [u8; 3],
    pub fonts: Vec<&'static [u8]>,
    pub interface: Interface,
    /// The folder that relative picture paths start from.
    pub pictures: PathBuf,
    /// Where pictures are kept at the size they are shown.
    pub picture_copies: PathBuf,
    pub invoke: Invoke,
    /// Decides what the close button does.
    pub closing: Box<dyn Fn() -> Closing>,
    /// Called when the app or Windows ends, with the last place of the window.
    pub leaving: Rc<dyn Fn(Place)>,
}

struct Reload {
    /// Whether the new page goes on where the old one was.
    keep: bool,
}
struct Message(String);

pub(crate) enum Wish {
    Show,
    Quit,
}

/// Reaches the running app from any thread.
#[derive(Clone)]
pub struct Messenger(BlitzShellProxy);

impl Messenger {
    /// Hands JSON to the interface, where it arrives as the data of a `native` event.
    pub fn send(&self, json: String) {
        self.0.send_event(BlitzShellEvent::embedder_event(Message(json)));
    }

    /// Builds the interface anew, with nothing it knew before.
    pub fn rebuild(&self) {
        self.0.send_event(BlitzShellEvent::embedder_event(Reload { keep: false }));
    }

    /// Ends the app as if the player had chosen Quit.
    pub fn quit(&self) {
        self.wish(Wish::Quit);
    }

    pub(crate) fn wish(&self, wish: Wish) {
        self.0.send_event(BlitzShellEvent::embedder_event(wish));
    }
}

/// Set by `CODEC_SYNTHETIC_INPUT` for tests: they post pointer messages while the real pointer is elsewhere,
/// and their window must not take the focus away from whoever is using the computer.
pub fn synthetic_input() -> bool {
    std::env::var_os("CODEC_SYNTHETIC_INPUT").is_some()
}

struct App {
    blitz: BlitzApplication<D2dWindowRenderer>,
    config: Config,
    frame: Option<&'static Frame>,
    shown: bool,
    pace: Option<Pace>,
}

/// Milliseconds since Windows started this process.
fn since_start() -> f64 {
    let ticks = |time: FILETIME| (time.dwHighDateTime as u64) << 32 | time.dwLowDateTime as u64;
    let [mut started, mut ended, mut kernel, mut user] = [FILETIME::default(); 4];
    unsafe {
        let _ = GetProcessTimes(GetCurrentProcess(), &mut started, &mut ended, &mut kernel, &mut user);
        (ticks(GetSystemTimePreciseAsFileTime()) - ticks(started)) as f64 / 1e4
    }
}

/// How fast the start was, how long frames take and how evenly they come, written to the log on exit when `CODEC_FRAMES` is set.
#[derive(Default)]
struct Pace {
    window: f64,
    picture: f64,
    work: Vec<f64>,
    resolve: Vec<f64>,
    paint: Vec<f64>,
    submit: Vec<f64>,
    gaps: Vec<f64>,
    last: Option<Instant>,
}

impl Pace {
    fn frame(&mut self, start: Instant) {
        let [begin, painted, drawn] = DRAWN.get();
        if drawn < start {
            return;
        }
        let span = |from: Instant, to: Instant| (to - from).as_secs_f64() * 1e3;
        self.work.push(span(start, drawn));
        self.resolve.push(span(start, begin));
        self.paint.push(span(begin, painted));
        self.submit.push(span(painted, drawn));
        if let Some(last) = self.last.replace(drawn) {
            let gap = (drawn - last).as_secs_f64() * 1e3;
            // A longer pause means that nothing was moving.
            if gap < 100.0 {
                self.gaps.push(gap);
            }
        }
    }
}

impl Drop for Pace {
    fn drop(&mut self) {
        let Self { window, picture, work, resolve, paint, submit, gaps, .. } = self;
        report("pace", format!("start: window after {window:.0} ms, first picture after {picture:.0} ms"));
        for (name, values) in
            [("work", work), ("- resolve", resolve), ("- paint", paint), ("- submit", submit), ("gap", gaps)]
        {
            values.sort_by(f64::total_cmp);
            let at = |part: f64| values.get(((values.len() as f64 - 1.0) * part) as usize).copied().unwrap_or(0.0);
            report("pace", format!(
                "{name}: {} frames, median {:.2} ms, p95 {:.2} ms, p99 {:.2} ms, max {:.2} ms",
                values.len(), at(0.5), at(0.95), at(0.99), at(1.0)
            ));
        }
    }
}

impl Config {
    /// The folder of the interface, where its own pictures lie.
    fn beside(&self) -> PathBuf {
        match &self.interface {
            Interface::Folder(folder) => folder.clone(),
            #[allow(unreachable_patterns)]
            _ => PathBuf::new(),
        }
    }

    pub(crate) fn content(&self) -> (f64, f64) {
        let (width, height) = self.place.map_or(self.size, |place| (place.width, place.height));
        (width.max(self.min_size.0), height.max(self.min_size.1))
    }

    fn page(&self, proxy: &BlitzShellProxy, kept: Option<String>) -> Page {
        let (script, style) = match &self.interface {
            Interface::Built { script, style } => (script.to_string(), style.to_string()),
            Interface::Folder(folder) => {
                let read = |name: &str| std::fs::read_to_string(folder.join(name)).unwrap_or_default();
                (read("app.js"), read("app.css"))
            }
        };
        let mut fonts = FontContext {
            source_cache: SourceCache::new_shared(),
            collection: Collection::new(CollectionOptions { shared: false, system_fonts: true }),
        };
        for font in &self.fonts {
            fonts.collection.register_fonts(Blob::new(Arc::new(*font)), None);
        }
        let pictures = Rc::new(Pictures::new([self.beside(), self.pictures.clone()], self.picture_copies.clone(), proxy.clone()));
        let scale = unsafe { GetDpiForSystem() } as f64 / 96.0;
        let physical = |length: f64| (length * scale).round() as u32;
        let viewport = Viewport::new(physical(self.content().0), physical(self.content().1), scale as f32, ColorScheme::Dark);
        Page::new(&script, &style, viewport, fonts, pictures, Rc::new(Videos::new(proxy.clone())), self.invoke.clone(), kept)
    }
}

#[cfg(feature = "devtools")]
fn is_devtools_key(event: &WindowEvent) -> bool {
    use winit::keyboard::{Key, NamedKey};
    matches!(event, WindowEvent::KeyboardInput { event, .. }
        if event.state.is_pressed() && event.logical_key == Key::Named(NamedKey::F12))
}

/// Reloads the interface whenever the bundler has written it anew.
fn follow(folder: PathBuf, proxy: BlitzShellProxy) {
    std::thread::spawn(move || unsafe {
        let path = HSTRING::from(folder.as_path());
        let Ok(changes) = FindFirstChangeNotificationW(&path, false, FILE_NOTIFY_CHANGE_LAST_WRITE) else { return };
        let stamp = || {
            ["app.js", "app.css"].map(|name| {
                folder.join(name).metadata().and_then(|m| m.modified()).unwrap_or(SystemTime::UNIX_EPOCH)
            })
        };
        let mut seen = stamp();
        while WaitForSingleObject(changes, INFINITE) == WAIT_OBJECT_0 {
            std::thread::sleep(Duration::from_millis(40));
            let now = stamp();
            if now != seen {
                seen = now;
                proxy.send_event(BlitzShellEvent::embedder_event(Reload { keep: true }));
            }
            if FindNextChangeNotification(changes).is_err() {
                return;
            }
        }
    });
}

pub struct Shell {
    event_loop: EventLoop,
    proxy: BlitzShellProxy,
    queue: Receiver<BlitzShellEvent>,
}

impl Default for Shell {
    fn default() -> Self {
        Self::new()
    }
}

impl Shell {
    pub fn new() -> Self {
        let event_loop = create_default_event_loop();
        let (proxy, queue) = BlitzShellProxy::new(event_loop.create_proxy());
        Self { event_loop, proxy, queue }
    }

    pub fn messenger(&self) -> Messenger {
        Messenger(self.proxy.clone())
    }

    pub fn run(self, config: Config) {
        run(self, config);
    }
}

fn run(shell: Shell, config: Config) {
    let Shell { event_loop, proxy, queue } = shell;
    if let Interface::Folder(folder) = &config.interface {
        follow(folder.clone(), proxy.clone());
    }
    let page = config.page(&proxy, None);
    let mut blitz = BlitzApplication::new(proxy, queue);
    let attributes = WindowAttributes::default()
        .with_title(config.title)
        .with_surface_size(winit::dpi::LogicalSize::new(config.content().0, config.content().1))
        .with_min_surface_size(winit::dpi::LogicalSize::new(config.min_size.0, config.min_size.1))
        .with_active(!synthetic_input())
        .with_visible(false);
    let pace = std::env::var_os("CODEC_FRAMES").map(|_| Pace::default());
    let [r, g, b] = config.background;
    let renderer = D2dWindowRenderer::new(Color::from_rgb8(r, g, b));
    blitz.add_window(WindowConfig::with_attributes(Box::new(page), renderer, attributes));
    event_loop.run_app(Box::new(App { blitz, config, frame: None, shown: false, pace })).unwrap();
}

impl App {
    fn handle(&mut self, event_loop: &dyn ActiveEventLoop, event: BlitzShellEvent) {
        let BlitzShellEvent::Embedder(message) = &event else {
            let first = matches!(event, BlitzShellEvent::ResumeReady { .. }) && !self.shown;
            if first {
                self.show();
            }
            self.blitz.handle_blitz_shell_event(event_loop, event);
            if let Some(pace) = self.pace.as_mut().filter(|_| first) {
                pace.picture = since_start();
            }
            return;
        };
        let proxy = self.blitz.proxy.clone();
        for view in self.blitz.windows.values_mut() {
            if let Some(Message(json)) = message.downcast_ref() {
                view.downcast_doc_mut::<Page>().script.emit("native", None, json);
                view.request_redraw();
            } else if let Some(wish) = message.downcast_ref::<Wish>() {
                match (wish, self.frame) {
                    (Wish::Show, Some(frame)) => {
                        if view.window.is_visible() == Some(false) {
                            view.downcast_doc_mut::<Page>().script.emit("native", None, r#"{"on":"shown"}"#);
                            view.redraw();
                            view.window.set_visible(true);
                        }
                        frame.come_forward();
                    }
                    (Wish::Quit, Some(frame)) => {
                        frame.retire();
                        view.window.set_visible(false);
                        (self.config.leaving)(frame.place());
                        event_loop.exit();
                    }
                    _ => {}
                }
            } else if message.is::<PicturesReady>() {
                view.downcast_doc_mut::<Page>().deliver_pictures();
                view.request_redraw();
            } else if message.is::<FrameReady>() {
                view.request_redraw();
            } else if let Some(&Reload { keep }) = message.downcast_ref::<Reload>() {
                let kept = keep.then(|| view.downcast_doc_mut::<Page>().script.keep()).flatten();
                let page = self.config.page(&proxy, kept);
                if let Some(frame) = self.frame {
                    frame.show(Rc::downgrade(page.document()));
                }
                let window = BlitzShellProvider::new(view.window.clone(), proxy.clone(), page.document().borrow().id());
                view.replace_document(Box::new(page), false);
                // The window would go on asking for frames of the page that is gone.
                view.doc.inner_mut().set_shell_provider(Arc::new(window));
                if !keep {
                    view.renderer.trim();
                }
                view.request_redraw();
            }
        }
    }

    /// The window appears in its background colour, while the graphics driver is still loading.
    fn show(&mut self) {
        self.shown = true;
        for view in self.blitz.windows.values_mut() {
            view.is_visible = true;
            if self.config.place.is_some_and(|place| place.maximized) {
                view.window.set_maximized(true);
            }
            view.window.set_visible(true);
        }
        if let Some(frame) = self.frame.filter(|_| !synthetic_input()) {
            frame.come_forward();
        }
        if let Some(pace) = &mut self.pace {
            pace.window = since_start();
        }
    }
}

impl ApplicationHandler for App {
    fn can_create_surfaces(&mut self, event_loop: &dyn ActiveEventLoop) {
        self.blitz.can_create_surfaces(event_loop);
        for view in self.blitz.windows.values_mut() {
            let Ok(RawWindowHandle::Win32(handle)) = view.window.window_handle().map(|h| h.as_raw()) else { continue };
            let page = Rc::downgrade(view.downcast_doc_mut::<Page>().document());
            self.frame.get_or_insert_with(|| Frame::attach(HWND(handle.hwnd.get() as _), page, Messenger(self.blitz.proxy.clone()), &self.config));
        }
    }

    fn destroy_surfaces(&mut self, event_loop: &dyn ActiveEventLoop) {
        self.blitz.destroy_surfaces(event_loop);
    }

    fn window_event(&mut self, event_loop: &dyn ActiveEventLoop, id: WindowId, event: WindowEvent) {
        watch(name(&event), || self.take(event_loop, id, event));
    }

    fn proxy_wake_up(&mut self, event_loop: &dyn ActiveEventLoop) {
        while let Ok(event) = self.blitz.event_queue.try_recv() {
            watch("a message", || self.handle(event_loop, event));
        }
    }

    fn about_to_wait(&mut self, event_loop: &dyn ActiveEventLoop) {
        self.blitz.about_to_wait(event_loop);
        for view in self.blitz.windows.values_mut() {
            let script = view.downcast_doc_mut::<Page>().script.clone();
            watch("a timer", || script.run_timers());
            let Some(timer) = script.next_timer() else { continue };
            let next = match event_loop.control_flow() {
                ControlFlow::WaitUntil(other) => other.min(timer),
                _ => timer,
            };
            event_loop.set_control_flow(ControlFlow::WaitUntil(next.max(Instant::now())));
        }
    }
}

fn name(event: &WindowEvent) -> &'static str {
    match event {
        WindowEvent::RedrawRequested => "a frame",
        WindowEvent::PointerButton { .. } => "a click",
        WindowEvent::KeyboardInput { .. } => "a key",
        WindowEvent::SurfaceResized(_) => "a new size",
        WindowEvent::CloseRequested => "closing",
        _ => "a window message",
    }
}

impl App {
    fn take(&mut self, event_loop: &dyn ActiveEventLoop, id: WindowId, event: WindowEvent) {
        if matches!(event, WindowEvent::CloseRequested) {
            match (self.config.closing)() {
                Closing::Quit => Messenger(self.blitz.proxy.clone()).wish(Wish::Quit),
                Closing::Hide => {
                    if let Some(view) = self.blitz.windows.get_mut(&id) {
                        view.window.set_visible(false);
                        view.downcast_doc_mut::<Page>().script.emit("native", None, r#"{"on":"hidden"}"#);
                        view.redraw();
                        view.renderer.trim();
                        view.downcast_doc_mut::<Page>().script.rest();
                    }
                }
                // The question is of no use in a minimized window.
                Closing::Stay => {
                    if let Some(frame) = self.frame {
                        frame.come_forward();
                    }
                }
            }
            return;
        }
        if let WindowEvent::PointerButton { button: ButtonSource::Mouse(MouseButton::Back), state, .. } = event {
            if state == ElementState::Pressed
                && let Some(view) = self.blitz.windows.get_mut(&id)
            {
                view.downcast_doc_mut::<Page>().script.emit("native", None, r#"{"on":"back"}"#);
                view.request_redraw();
            }
            return;
        }
        let resized = matches!(event, WindowEvent::SurfaceResized(_));
        let start = matches!(event, WindowEvent::RedrawRequested).then(Instant::now);
        #[cfg(feature = "devtools")]
        if is_devtools_key(&event)
            && let Some(view) = self.blitz.windows.get(&id)
        {
            let document = view.doc.inner().id();
            self.blitz.open_devtools(document);
            return;
        }
        self.blitz.window_event(event_loop, id, event);
        if resized
            && self.shown
            && let Some(view) = self.blitz.windows.get_mut(&id)
        {
            view.redraw();
        }
        if let (Some(pace), Some(start)) = (&mut self.pace, start) {
            pace.frame(start);
        }
    }
}
