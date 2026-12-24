use std::cell::{Cell, RefCell};
use std::rc::Weak;
use std::sync::atomic::{AtomicIsize, Ordering};

use blitz_dom::{BaseDocument, LocalName};
use windows::Win32::Foundation::{COLORREF, CloseHandle, HANDLE, HWND, LPARAM, LRESULT, POINT, RECT, WPARAM};
use windows::Win32::Graphics::Dwm::{DWMWA_USE_IMMERSIVE_DARK_MODE, DwmSetWindowAttribute};
use windows::Win32::Graphics::Gdi::{
    CreateSolidBrush, DeleteObject, FillRect, HDC, MONITOR_DEFAULTTONULL, MonitorFromPoint, ScreenToClient,
};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::Controls::WM_MOUSELEAVE;
use windows::Win32::UI::HiDpi::{GetDpiForWindow, GetSystemMetricsForDpi};
use windows::Win32::UI::Input::KeyboardAndMouse::{TME_LEAVE, TME_NONCLIENT, TRACKMOUSEEVENT, TrackMouseEvent};
use windows::Win32::System::Threading::{OpenProcess, PROCESS_SYNCHRONIZE, WaitForSingleObject};
use windows::Win32::UI::Shell::{
    DefSubclassProc, NIF_ICON, NIF_MESSAGE, NIF_TIP, NIM_ADD, NIM_DELETE, NOTIFYICONDATAW, SetWindowSubclass, Shell_NotifyIconW,
};
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::{BOOL, PCWSTR, w};

use crate::app::{Config, Messenger, Place, Wish};

const WM_ICON: u32 = WM_APP + 0x51;
const WM_SHOW_AGAIN: u32 = WM_APP + 0x52;
const INSTANCE: PCWSTR = w!("Codec.Instance");

static WINDOW: AtomicIsize = AtomicIsize::new(0);

/// The handle of the app's window, for native dialogs that belong to it.
pub fn window() -> isize {
    WINDOW.load(Ordering::Relaxed)
}

/// Asks like the system does, so the app may stay open instead.
pub fn ask_to_close() {
    let _ = unsafe { PostMessageW(Some(HWND(window() as _)), WM_CLOSE, WPARAM(0), LPARAM(0)) };
}

/// Brings an instance that already runs to the front. False when there is none.
pub fn reach_running(instance: u32) -> bool {
    unsafe extern "system" fn look(hwnd: HWND, search: LPARAM) -> BOOL {
        let search = unsafe { &mut *(search.0 as *mut (usize, HWND)) };
        if unsafe { GetPropW(hwnd, INSTANCE) }.0 as usize == search.0 {
            search.1 = hwnd;
        }
        BOOL(search.1.is_invalid() as i32)
    }
    let mut search = (instance as usize, HWND::default());
    unsafe {
        let _ = EnumWindows(Some(look), LPARAM(&mut search as *mut _ as isize));
        if search.1.is_invalid() {
            return false;
        }
        let _ = AllowSetForegroundWindow(ASFW_ANY);
        PostMessageW(Some(search.1), WM_SHOW_AGAIN, WPARAM(0), LPARAM(0)).is_ok()
    }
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
            let _ = SetPropW(hwnd, INSTANCE, Some(HANDLE(config.instance as usize as _)));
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
            Place {
                x: rect.left,
                y: rect.top,
                width: ((rect.right - rect.left - 2 * edge) as f64 / scale).round(),
                height: ((rect.bottom - rect.top - edge) as f64 / scale).round(),
                maximized,
            }
        }
    }

    /// Brings the window back from the notification area or the taskbar.
    pub fn come_forward(&self) {
        unsafe {
            let _ = Shell_NotifyIconW(NIM_DELETE, &self.icon());
            if IsIconic(self.hwnd).as_bool() {
                let _ = ShowWindow(self.hwnd, SW_RESTORE);
            }
            let _ = SetForegroundWindow(self.hwnd);
        }
    }

    fn icon(&self) -> NOTIFYICONDATAW {
        NOTIFYICONDATAW { cbSize: size_of::<NOTIFYICONDATAW>() as u32, hWnd: self.hwnd, uID: 1, ..Default::default() }
    }

    pub fn show_icon(&self, title: &str) {
        let mut icon = self.icon();
        icon.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        icon.uCallbackMessage = WM_ICON;
        for (to, from) in icon.szTip.iter_mut().zip(title.encode_utf16()) {
            *to = from;
        }
        unsafe {
            icon.hIcon = HICON(SendMessageW(self.hwnd, WM_GETICON, Some(WPARAM(ICON_SMALL as usize)), None).0 as _);
            let _ = Shell_NotifyIconW(NIM_ADD, &icon);
        }
    }

    fn icon_menu(&self) {
        const OPEN: usize = 1;
        const QUIT: usize = 2;
        unsafe {
            let Ok(menu) = CreatePopupMenu() else { return };
            let _ = AppendMenuW(menu, MF_STRING, OPEN, w!("Open Codec"));
            let _ = AppendMenuW(menu, MF_STRING, QUIT, w!("Quit"));
            let _ = SetMenuDefaultItem(menu, OPEN as u32, 0);
            let mut at = POINT::default();
            let _ = GetCursorPos(&mut at);
            // Without the foreground the menu would not close when the player clicks elsewhere.
            let _ = SetForegroundWindow(self.hwnd);
            let chosen = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, at.x, at.y, None, self.hwnd, None);
            let _ = DestroyMenu(menu);
            match chosen.0 as usize {
                OPEN => self.messenger.wish(Wish::Show),
                QUIT => {
                    let _ = Shell_NotifyIconW(NIM_DELETE, &self.icon());
                    self.messenger.wish(Wish::Quit);
                }
                _ => {}
            }
        }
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
        WM_ICON => {
            match lparam.0 as u32 & 0xffff {
                WM_LBUTTONUP => frame.messenger.wish(Wish::Show),
                WM_RBUTTONUP => frame.icon_menu(),
                _ => {}
            }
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
            let mut track = TRACKMOUSEEVENT {
                cbSize: size_of::<TRACKMOUSEEVENT>() as u32,
                dwFlags: TME_LEAVE | TME_NONCLIENT,
                hwndTrack: hwnd,
                dwHoverTime: 0,
            };
            let _ = unsafe { TrackMouseEvent(&mut track) };
            let p = in_client(lparam);
            forward(WM_MOUSEMOVE, WPARAM(0), LPARAM(((p.y << 16) | (p.x & 0xffff)) as isize));
            LRESULT(0)
        }
        WM_MOUSELEAVE if frame.over_maximize.get() || frame.synthetic_input => LRESULT(0),
        WM_NCMOUSELEAVE | WM_NCMOUSEMOVE if frame.over_maximize.replace(false) => {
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
