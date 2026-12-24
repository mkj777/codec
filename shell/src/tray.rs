//! The icon in the notification area, and an app that is nothing but this icon until somebody needs it.

use windows::Win32::Foundation::{HANDLE, HWND, LPARAM, LRESULT, POINT, WPARAM};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::HiDpi::{DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2, SetProcessDpiAwarenessContext};
use windows::Win32::UI::Shell::{
    NIF_ICON, NIF_MESSAGE, NIF_TIP, NIM_ADD, NIM_DELETE, NOTIFYICONDATAW, Shell_NotifyIconW,
};
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::{HSTRING, PCWSTR, w};

use crate::frame::{INSTANCE, WM_SHOW_AGAIN};

/// Sent by the icon to its window.
pub const WM_TRAY: u32 = WM_APP + 0x51;

#[derive(Clone, Copy, PartialEq)]
pub enum Choice {
    Quit,
    Open,
}

fn icon(hwnd: HWND) -> NOTIFYICONDATAW {
    NOTIFYICONDATAW { cbSize: size_of::<NOTIFYICONDATAW>() as u32, hWnd: hwnd, uID: 1, ..Default::default() }
}

/// Adds the icon under the title of its window.
pub fn add(hwnd: HWND) {
    let mut icon = icon(hwnd);
    icon.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
    icon.uCallbackMessage = WM_TRAY;
    unsafe {
        GetWindowTextW(hwnd, &mut icon.szTip);
        let module = GetModuleHandleW(None).unwrap_or_default();
        let (width, height) = (GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON));
        // A build script puts the app's icon at resource 1.
        if let Ok(picture) = LoadImageW(Some(module.into()), PCWSTR(1 as _), IMAGE_ICON, width, height, LR_SHARED) {
            icon.hIcon = HICON(picture.0);
        }
        let _ = Shell_NotifyIconW(NIM_ADD, &icon);
    }
}

pub fn remove(hwnd: HWND) {
    let _ = unsafe { Shell_NotifyIconW(NIM_DELETE, &icon(hwnd)) };
}

/// The message that says a new taskbar started, which knows none of the icons of the old one.
pub fn new_taskbar() -> u32 {
    unsafe { RegisterWindowMessageW(w!("TaskbarCreated")) }
}

/// What the player chose at the icon.
pub fn choice(hwnd: HWND, message: LPARAM) -> Option<Choice> {
    match message.0 as u32 & 0xffff {
        WM_LBUTTONUP => Some(Choice::Open),
        WM_RBUTTONUP => ask(hwnd),
        _ => None,
    }
}

fn ask(hwnd: HWND) -> Option<Choice> {
    const OPEN: usize = 1;
    const QUIT: usize = 2;
    unsafe {
        let menu = CreatePopupMenu().ok()?;
        let _ = AppendMenuW(menu, MF_STRING, OPEN, w!("Open Codec"));
        let _ = AppendMenuW(menu, MF_STRING, QUIT, w!("Quit"));
        let _ = SetMenuDefaultItem(menu, OPEN as u32, 0);
        let mut at = POINT::default();
        let _ = GetCursorPos(&mut at);
        // Without the foreground the menu would not close when the player clicks elsewhere.
        let _ = SetForegroundWindow(hwnd);
        let chosen = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, at.x, at.y, None, hwnd, None);
        let _ = DestroyMenu(menu);
        match chosen.0 as usize {
            OPEN => Some(Choice::Open),
            QUIT => Some(Choice::Quit),
            _ => None,
        }
    }
}

/// Shows the icon and nothing else until the player opens the app (true) or quits it (false).
pub fn wait_in_tray(title: &str, instance: u32) -> bool {
    unsafe {
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let module = GetModuleHandleW(None).unwrap_or_default();
        let class = WNDCLASSW {
            lpfnWndProc: Some(procedure),
            hInstance: module.into(),
            lpszClassName: w!("Codec.Tray"),
            ..Default::default()
        };
        RegisterClassW(&class);
        let title = HSTRING::from(title);
        let window =
            CreateWindowExW(WS_EX_TOOLWINDOW, class.lpszClassName, &title, WS_POPUP, 0, 0, 0, 0, None, None, Some(module.into()), None);
        let Ok(hwnd) = window else { return true };
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, new_taskbar() as isize);
        let _ = SetPropW(hwnd, INSTANCE, Some(HANDLE(instance as usize as _)));
        add(hwnd);
        let mut message = MSG::default();
        while GetMessageW(&mut message, None, 0, 0).0 > 0 {
            DispatchMessageW(&message);
        }
        remove(hwnd);
        let _ = DestroyWindow(hwnd);
        message.wParam.0 == Choice::Open as usize
    }
}

unsafe extern "system" fn procedure(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    let chosen = match message {
        WM_TRAY => choice(hwnd, lparam),
        WM_SHOW_AGAIN => Some(Choice::Open),
        WM_CLOSE => Some(Choice::Quit),
        _ if message != 0 && message as isize == unsafe { GetWindowLongPtrW(hwnd, GWLP_USERDATA) } => {
            add(hwnd);
            None
        }
        _ => return unsafe { DefWindowProcW(hwnd, message, wparam, lparam) },
    };
    if let Some(chosen) = chosen {
        unsafe { PostQuitMessage(chosen as i32) };
    }
    LRESULT(0)
}
