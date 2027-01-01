use std::cell::{Cell, RefCell};
use std::rc::{Rc, Weak};
use std::sync::atomic::{AtomicIsize, Ordering};
use std::time::Duration;

use blitz_dom::{BaseDocument, LocalName};
use windows::Win32::Foundation::{
    COLORREF, CloseHandle, ERROR_ALREADY_EXISTS, GetLastError, HANDLE, HWND, LPARAM, LRESULT, POINT, RECT, WPARAM,
};
use windows::Win32::Graphics::Dwm::{DWMWA_USE_IMMERSIVE_DARK_MODE, DwmSetWindowAttribute};
use windows::Win32::Graphics::Gdi::{
    CreateSolidBrush, DeleteObject, FillRect, GetMonitorInfoW, HDC, MONITOR_DEFAULTTONEAREST, MONITOR_DEFAULTTONULL,
    MONITORINFO, MonitorFromPoint, MonitorFromRect, ScreenToClient,
};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::Controls::WM_MOUSELEAVE;
use windows::Win32::UI::HiDpi::{GetDpiForWindow, GetSystemMetricsForDpi};
use windows::Win32::UI::Input::KeyboardAndMouse::{TME_LEAVE, TME_NONCLIENT, TRACKMOUSEEVENT, TrackMouseEvent};
use windows::Win32::System::Threading::{CreateMutexW, OpenProcess, PROCESS_SYNCHRONIZE, WaitForSingleObject};
use windows::Win32::UI::Shell::{DefSubclassProc, SetWindowSubclass};
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::{BOOL, HSTRING, PCWSTR, w};

use crate::app::{Config, Messenger, Place, Wish};
use crate::tray::{self, Choice, WM_TRAY};

pub const WM_SHOW_AGAIN: u32 = WM_APP + 0x52;
const INSTANCE: PCWSTR = w!("Codec.Instance");

static WINDOW: AtomicIsize = AtomicIsize::new(0);

/// The handle of the app's window, for native dialogs that belong to it.
pub fn window() -> isize {
    WINDOW.load(Ordering::Relaxed)
}

/// For an end that skips the window, which would leave its icon behind.
pub fn remove_icon() {
    tray::remove(HWND(window() as _));
}

/// Asks like the system does, so the app may stay open instead.
pub fn ask_to_close() {
    let _ = unsafe { PostMessageW(Some(HWND(window() as _)), WM_CLOSE, WPARAM(0), LPARAM(0)) };
}

/// Marks the window that stands for an instance. Programs with fewer rights may reach it too, for when Sundown runs as
/// administrator.
pub fn mark(hwnd: HWND, instance: u32) {
    unsafe {
        let _ = SetPropW(hwnd, INSTANCE, Some(HANDLE(instance as usize as _)));
        for message in [WM_SHOW_AGAIN, tray::new_taskbar()] {
            let _ = ChangeWindowMessageFilterEx(hwnd, message, MSGFLT_ALLOW, None);
        }
    }
}

/// The window of an instance that already runs, or the one behind its icon.
fn running(instance: u32) -> Option<HWND> {
    unsafe extern "system" fn look(hwnd: HWND, search: LPARAM) -> BOOL {
        let search = unsafe { &mut *(search.0 as *mut (usize, HWND)) };
        if unsafe { GetPropW(hwnd, INSTANCE) }.0 as usize == search.0 {
            search.1 = hwnd;
        }
        BOOL(search.1.is_invalid() as i32)
    }
    let mut search = (instance as usize, HWND::default());
    let _ = unsafe { EnumWindows(Some(look), LPARAM(&mut search as *mut _ as isize)) };
    (!search.1.is_invalid()).then_some(search.1)
}

/// Makes this program the only one of its instance until it ends. False when another one runs, which then comes to
/// the front if `show` is set.
pub fn claim(instance: u32, show: bool) -> bool {
    let name = HSTRING::from(format!("Codec.{instance:08x}"));
    // One that is starting has no window yet, and one that is ending has none any more.
    for _ in 0..200 {
        unsafe {
            // One that runs as administrator does not even let others open its mutex.
            if let Ok(mutex) = CreateMutexW(None, false, &name) {
                if GetLastError() != ERROR_ALREADY_EXISTS {
                    return true;
                }
                let _ = CloseHandle(mutex);
            }
            if !show {
                return false;
            }
            if let Some(window) = running(instance) {
                let _ = AllowSetForegroundWindow(ASFW_ANY);
                let _ = PostMessageW(Some(window), WM_SHOW_AGAIN, WPARAM(0), LPARAM(0));
                return false;
            }
        }
        std::thread::sleep(Duration::from_millis(50));
    }
    false
}

/// Waits a few seconds for another process to end.
pub fn wait_for(process: u32) {
    unsafe {
        if let Ok(handle) = OpenProcess(PROCESS_SYNCHRONIZE, false, process) {
            WaitForSingleObject(handle, 10_000);
            let _ = CloseHandle(handle);
        }
    }
}

/// Keeps the native window with its shadow, snapping and animations, and gives its title bar to the page.
///
/// Elements marked `data-window="drag"` move the window and `data-window="maximize"` offers snap layouts.
pub struct Frame {
    hwnd: HWND,
    messenger: Messenger,
    page: RefCell<Weak<RefCell<BaseDocument>>>,
    over_maximize: Cell<bool>,
    has_icon: Cell<bool>,
    leaving: Rc<dyn Fn(Place)>,
    new_taskbar: u32,
    synthetic_input: bool,
    background: COLORREF,
}

#[derive(PartialEq)]
enum Part {
    Page,
    Drag,
    Maximize,
}

fn border(hwnd: HWND) -> i32 {
    unsafe {
        let dpi = GetDpiForWindow(hwnd);
        GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi)
    }
}

impl Frame {
    pub fn attach(hwnd: HWND, page: Weak<RefCell<BaseDocument>>, messenger: Messenger, config: &Config) -> &'static Frame {
        let frame: &'static Frame =
            Box::leak(Box::new(Frame {
                hwnd,
                messenger,
                page: RefCell::new(page),
                over_maximize: Cell::new(false),
                has_icon: Cell::new(true),
                leaving: config.leaving.clone(),
                new_taskbar: tray::new_taskbar(),
                synthetic_input: crate::app::synthetic_input(),
                background: COLORREF(u32::from_le_bytes([config.background[0], config.background[1], config.background[2], 0])),
            }));
        unsafe {
            let dark = 1i32;
            let _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark as *const _ as _, 4);
            let _ = SetWindowSubclass(hwnd, Some(procedure), 1, frame as *const _ as usize);
            let module = GetModuleHandleW(None).unwrap_or_default();
            for (kind, metric) in [(ICON_BIG, SM_CXICON), (ICON_SMALL, SM_CXSMICON)] {
                let size = GetSystemMetricsForDpi(metric, GetDpiForWindow(hwnd));
                // A build script puts the app's icon at resource 1.
                let icon = LoadImageW(Some(module.into()), PCWSTR(1 as _), IMAGE_ICON, size, size, LR_SHARED);
                if let Ok(icon) = icon {
                    SendMessageW(hwnd, WM_SETICON, Some(WPARAM(kind as usize)), Some(LPARAM(icon.0 as isize)));
                }
            }
            WINDOW.store(hwnd.0 as isize, Ordering::Relaxed);
            mark(hwnd, config.instance);
            tray::add(hwnd);
            let move_only = SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE;
            if let Some(place) = config.place {
                let grip = POINT { x: place.x + 60, y: place.y + 20 };
                if !MonitorFromPoint(grip, MONITOR_DEFAULTTONULL).is_invalid() {
                    let _ = SetWindowPos(hwnd, None, place.x, place.y, 0, 0, move_only);
                }
            }
            let size = config.content();
            let scale = GetDpiForWindow(hwnd) as f64 / 96.0;
            let edge = border(hwnd);
            let width = (size.0 * scale).round() as i32 + 2 * edge;
            let height = (size.1 * scale).round() as i32 + edge;
            let flags = SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE;
            let _ = SetWindowPos(hwnd, None, 0, 0, width, height, flags);
        }
        frame
    }

    pub fn place(&self) -> Place {
        let mut state = WINDOWPLACEMENT { length: size_of::<WINDOWPLACEMENT>() as u32, ..Default::default() };
        unsafe {
            let _ = GetWindowPlacement(self.hwnd, &mut state);
            let scale = GetDpiForWindow(self.hwnd) as f64 / 96.0;
            let (rect, edge) = (state.rcNormalPosition, border(self.hwnd));
            let maximized = state.showCmd == SW_SHOWMAXIMIZED.0 as u32 || state.flags.contains(WPF_RESTORETOMAXIMIZED);
            // The placement counts from the corner of the work area, the position is set from that of the screen.
            let mut monitor = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
            let _ = GetMonitorInfoW(MonitorFromRect(&rect, MONITOR_DEFAULTTONEAREST), &mut monitor);
            Place {
                x: rect.left + monitor.rcWork.left - monitor.rcMonitor.left,
                y: rect.top + monitor.rcWork.top - monitor.rcMonitor.top,
                width: ((rect.right - rect.left - 2 * edge) as f64 / scale).round(),
                height: ((rect.bottom - rect.top - edge) as f64 / scale).round(),
                maximized,
            }
        }
    }

    /// Brings the window back from the notification area or the taskbar.
    pub fn come_forward(&self) {
        unsafe {
            if IsIconic(self.hwnd).as_bool() {
                let _ = ShowWindow(self.hwnd, SW_RESTORE);
            }
            let _ = SetForegroundWindow(self.hwnd);
        }
    }

    fn remove_icon(&self) {
        if self.has_icon.replace(false) {
            tray::remove(self.hwnd);
        }
    }

    /// Makes way for the next start, which would otherwise reach a window that is about to go.
    pub fn retire(&self) {
        self.remove_icon();
        let _ = unsafe { RemovePropW(self.hwnd, INSTANCE) };
    }

    pub fn show(&self, page: Weak<RefCell<BaseDocument>>) {
        self.page.replace(page);
    }

    fn part(&self, hwnd: HWND, point: POINT) -> Part {
        let Some(page) = self.page.borrow().upgrade() else { return Part::Page };
        let Ok(doc) = page.try_borrow() else { return Part::Page };
        let scale = unsafe { GetDpiForWindow(hwnd) } as f32 / 96.0;
        let mut next = doc.hit(point.x as f32 / scale, point.y as f32 / scale).map(|hit| hit.node_id);
        while let Some(node) = next.and_then(|id| doc.get_node(id)) {
            match node.attr(LocalName::from("data-window")) {
                Some("drag") => return Part::Drag,
                Some("maximize") => return Part::Maximize,
                Some(_) => return Part::Page,
                None => {}
            }
            next = node.parent;
        }
        Part::Page
    }
}

fn point(lparam: LPARAM) -> POINT {
    POINT { x: lparam.0 as i16 as i32, y: (lparam.0 >> 16) as i16 as i32 }
}

unsafe extern "system" fn procedure(
    hwnd: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
    _id: usize,
    data: usize,
) -> LRESULT {
    let frame = unsafe { &*(data as *const Frame) };
    let forward = |message, wparam, lparam| unsafe { DefSubclassProc(hwnd, message, wparam, lparam) };
    let in_client = |lparam| {
        let mut p = point(lparam);
        let _ = unsafe { ScreenToClient(hwnd, &mut p) };
        p
    };
    let on_maximize = wparam.0 == HTMAXBUTTON as usize;
    match message {
        // Seen until the first picture is there.
        WM_ERASEBKGND => unsafe {
            let mut area = RECT::default();
            let _ = GetClientRect(hwnd, &mut area);
            let brush = CreateSolidBrush(frame.background);
            FillRect(HDC(wparam.0 as _), &area, brush);
            let _ = DeleteObject(brush.into());
            LRESULT(1)
        },
        WM_SHOW_AGAIN => {
            frame.messenger.wish(Wish::Show);
            LRESULT(0)
        }
        WM_TRAY => {
            match tray::choice(hwnd, lparam) {
                Some(Choice::Open) => frame.messenger.wish(Wish::Show),
                Some(Choice::Quit) => frame.messenger.wish(Wish::Quit),
                None => {}
            }
            LRESULT(0)
        }
        _ if message == frame.new_taskbar && frame.has_icon.get() => {
            tray::add(hwnd);
            LRESULT(0)
        }
        // Windows ends the process as soon as this returns.
        WM_ENDSESSION if wparam.0 != 0 => {
            (frame.leaving)(frame.place());
            frame.remove_icon();
            LRESULT(0)
        }
        WM_NCCALCSIZE if wparam.0 != 0 => unsafe {
            let sizes = &mut *(lparam.0 as *mut NCCALCSIZE_PARAMS);
            let top = sizes.rgrc[0].top;
            let result = DefWindowProcW(hwnd, message, wparam, lparam);
            if result.0 == 0 {
                sizes.rgrc[0].top = top + if IsZoomed(hwnd).as_bool() { border(hwnd) } else { 0 };
            }
            result
        },
        WM_NCACTIVATE => forward(message, wparam, LPARAM(-1)),
        WM_NCHITTEST => unsafe {
            let hit = DefWindowProcW(hwnd, message, wparam, lparam);
            if hit.0 != HTCLIENT as isize {
                return hit;
            }
            let p = in_client(lparam);
            let edge = border(hwnd);
            if p.y < edge * 2 / 3 && !IsZoomed(hwnd).as_bool() {
                let mut client = RECT::default();
                let _ = GetClientRect(hwnd, &mut client);
                return LRESULT(if p.x < edge {
                    HTTOPLEFT
                } else if p.x >= client.right - edge {
                    HTTOPRIGHT
                } else {
                    HTTOP
                } as isize);
            }
            LRESULT(match frame.part(hwnd, p) {
                Part::Page => HTCLIENT,
                Part::Drag => HTCAPTION,
                Part::Maximize => HTMAXBUTTON,
            } as isize)
        },
        // The page draws the maximize button, so it has to see the pointer although Windows owns that spot.
        WM_NCMOUSEMOVE if on_maximize => {
            frame.over_maximize.set(true);
            let p = in_client(lparam);
            forward(WM_MOUSEMOVE, WPARAM(0), LPARAM(((p.y << 16) | (p.x & 0xffff)) as isize));
            let mut track = TRACKMOUSEEVENT {
                cbSize: size_of::<TRACKMOUSEEVENT>() as u32,
                dwFlags: TME_LEAVE | TME_NONCLIENT,
                hwndTrack: hwnd,
                dwHoverTime: 0,
            };
            let _ = unsafe { TrackMouseEvent(&mut track) };
            LRESULT(0)
        }
        // Windows reports the real pointer, which is somewhere else during a test. The test marks its own reports.
        WM_MOUSELEAVE | WM_NCMOUSELEAVE if frame.synthetic_input && wparam.0 == 0 => LRESULT(0),
        WM_MOUSELEAVE if frame.over_maximize.get() => LRESULT(0),
        // The button beside it may see the pointer before Windows says that it left this one.
        WM_NCMOUSELEAVE | WM_NCMOUSEMOVE | WM_MOUSEMOVE if frame.over_maximize.replace(false) => {
            forward(WM_MOUSELEAVE, WPARAM(0), LPARAM(0));
            forward(message, wparam, lparam)
        }
        WM_NCLBUTTONDOWN | WM_NCLBUTTONDBLCLK if on_maximize => LRESULT(0),
        WM_NCLBUTTONUP if on_maximize => unsafe {
            let _ = ShowWindow(hwnd, if IsZoomed(hwnd).as_bool() { SW_RESTORE } else { SW_MAXIMIZE });
            LRESULT(0)
        },
        _ => forward(message, wparam, lparam),
    }
}
