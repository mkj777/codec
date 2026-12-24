use std::cell::{Cell, RefCell};
use std::rc::Weak;

use blitz_dom::{BaseDocument, LocalName};
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, POINT, RECT, WPARAM};
use windows::Win32::Graphics::Dwm::{DWMWA_USE_IMMERSIVE_DARK_MODE, DwmSetWindowAttribute};
use windows::Win32::Graphics::Gdi::ScreenToClient;
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::Controls::WM_MOUSELEAVE;
use windows::Win32::UI::HiDpi::{GetDpiForWindow, GetSystemMetricsForDpi};
use windows::Win32::UI::Input::KeyboardAndMouse::{TME_LEAVE, TME_NONCLIENT, TRACKMOUSEEVENT, TrackMouseEvent};
use windows::Win32::UI::Shell::{DefSubclassProc, SetWindowSubclass};
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::PCWSTR;

/// Keeps the native window with its shadow, snapping and animations, and gives its title bar to the page.
///
/// Elements marked `data-window="drag"` move the window and `data-window="maximize"` offers snap layouts.
pub struct Frame {
    page: RefCell<Weak<RefCell<BaseDocument>>>,
    over_maximize: Cell<bool>,
    synthetic_input: bool,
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
    pub fn attach(hwnd: HWND, page: Weak<RefCell<BaseDocument>>, size: (f64, f64)) -> &'static Frame {
        let frame: &'static Frame =
            Box::leak(Box::new(Frame {
                page: RefCell::new(page),
                over_maximize: Cell::new(false),
                synthetic_input: crate::app::synthetic_input(),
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
            let scale = GetDpiForWindow(hwnd) as f64 / 96.0;
            let edge = border(hwnd);
            let width = (size.0 * scale).round() as i32 + 2 * edge;
            let height = (size.1 * scale).round() as i32 + edge;
            let flags = SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE;
            let _ = SetWindowPos(hwnd, None, 0, 0, width, height, flags);
        }
        frame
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
