//! Explicit requests from a taskbar, independent of snap/drop and Alt+Tab.
use super::*;

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Transfer {
    Here,
    Sent,
    Denied,
    Gone,
}

fn display(m: HMONITOR) -> Option<MONITORINFO> {
    let mut info = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
    unsafe { GetMonitorInfoW(m, &mut info).as_bool().then_some(info) }
}
fn dpi(m: HMONITOR) -> f32 {
    let (mut x, mut y) = (96, 96);
    unsafe {
        let _ = GetDpiForMonitor(m, MDT_EFFECTIVE_DPI, &mut x, &mut y);
    }
    x.max(1) as f32
}
pub fn live_monitor(h: isize) -> isize {
    unsafe { id_of(MonitorFromWindow(hwnd(h), MONITOR_DEFAULTTONULL)) }
}
pub fn task_manager(h: isize) -> bool {
    if class(hwnd(h)) != "TaskManagerWindow" {
        return false;
    }
    let mut buf = [0u16; 1024];
    let len = unsafe { windows::Win32::System::SystemInformation::GetSystemDirectoryW(Some(&mut buf)) } as usize;
    if len == 0 || len >= buf.len() {
        return false;
    }
    let system = String::from_utf16_lossy(&buf[..len]);
    crate::util::process_path(pid(hwnd(h))).is_some_and(|path| path.eq_ignore_ascii_case(&format!(r"{system}\Taskmgr.exe")))
}

// A normal user can be refused even when switching to an existing Task Manager
// is allowed. Offer one standard Windows consent prompt for this click only.
// No general elevated window or process operations, no service or saved grants.
pub fn request_task_move(h: isize, target: isize) -> bool {
    use std::sync::atomic::{AtomicBool, Ordering};
    static BUSY: AtomicBool = AtomicBool::new(false);
    let p = pid(hwnd(h));
    if !task_manager(h) || !elevated(p) {
        return false;
    }
    let Ok(exe) = std::env::current_exe() else { return false };
    if BUSY.swap(true, Ordering::AcqRel) {
        return true;
    }
    crate::util::thread("task-manager-move", move || {
        if task_manager(h) && p == pid(hwnd(h)) && live_monitor(h) != target {
            crate::util::run(&exe.to_string_lossy(), &format!("--bring-task-manager {h} {p} {target}"), true);
        }
        BUSY.store(false, Ordering::Release);
    });
    true
}
pub fn approved_task_move(h: isize, process: u32, target: isize) -> bool {
    if process == 0 || target == 0 || !task_manager(h) || pid(hwnd(h)) != process {
        return false;
    }
    if !matches!(bring(h, target), Transfer::Sent | Transfer::Here) {
        return false;
    }
    for _ in 0..16 {
        if !task_manager(h) || pid(hwnd(h)) != process {
            return false;
        }
        if live_monitor(h) == target {
            activate(h);
            return true;
        }
        std::thread::sleep(Duration::from_millis(25));
    }
    false
}
// Preserve edge alignment as well as the normal size. Unlike a drop, a click
// must not snap a free window to a half or maximise it.
fn relocate(r: Rect, old: Rect, new: Rect, factor: f32, resize: bool) -> Rect {
    fn axis(pos: f32, span: f32, start: f32, length: f32, dest: f32, available: f32, k: f32, resize: bool) -> (f32, f32) {
        let fraction = if length > span { ((pos - start) / (length - span)).clamp(0., 1.) } else { 0.5 };
        let mut extent = (span * k).round().max(1.);
        if resize {
            extent = extent.min(available);
        }
        ((dest + fraction * (available - extent).max(0.)).round(), extent)
    }
    let (x, w) = axis(r.x, r.w, old.x, old.w, new.x, new.w, factor, resize);
    let (y, h) = axis(r.y, r.h, old.y, old.h, new.y, new.h, factor, resize);
    rect(x, y, w, h)
}

pub fn bring(h: isize, monitor: isize) -> Transfer {
    let w = hwnd(h);
    if monitor == 0 || !exists(h) || on_taskbar(w, || false).is_none() {
        return Transfer::Gone;
    }
    unsafe {
        let src = MonitorFromWindow(w, MONITOR_DEFAULTTONEAREST);
        let dst = HMONITOR(monitor as _);
        if src == dst {
            return Transfer::Here;
        }
        let (Some(a), Some(b)) = (display(src), display(dst)) else { return Transfer::Gone };
        let mut place = WINDOWPLACEMENT { length: size_of::<WINDOWPLACEMENT>() as u32, ..Default::default() };
        if GetWindowPlacement(w, &mut place).is_err() {
            return Transfer::Denied;
        }
        let style = GetWindowLongW(w, GWL_STYLE) as u32;
        let fixed = style & WS_THICKFRAME.0 == 0;
        let zoom = IsZoomed(w).as_bool() || IsIconic(w).as_bool() && place.flags.contains(WPF_RESTORETOMAXIMIZED);
        // WINDOWPLACEMENT is in workspace coordinates for application windows.
        let work = |m: MONITORINFO| {
            let mut r = from(m.rcWork);
            if GetWindowLongW(w, GWL_EXSTYLE) as u32 & WS_EX_TOOLWINDOW.0 == 0 {
                r.x = m.rcMonitor.left as f32;
                r.y = m.rcMonitor.top as f32;
            }
            r
        };
        let old = from(place.rcNormalPosition);
        if old.w <= 0. || old.h <= 0. {
            return Transfer::Gone;
        }
        let r = if fixed && place.rcNormalPosition == a.rcMonitor { from(b.rcMonitor) } else { relocate(old, work(a), work(b), dpi(dst) / dpi(src), !fixed) };
        place.rcNormalPosition = RECT { left: r.x as i32, top: r.y as i32, right: r.right() as i32, bottom: r.bottom() as i32 };
        place.flags = WPF_ASYNCWINDOWPLACEMENT;
        place.showCmd = SW_SHOWNOACTIVATE.0 as u32;
        if SetWindowPlacement(w, &place).is_err() {
            return Transfer::Denied;
        }
        if zoom {
            // Maximising an already maximised window keeps it on the old monitor.
            // First restore at the new location, then maximise in the same queue.
            if GetWindowThreadProcessId(w, None) == GetCurrentThreadId() {
                let _ = ShowWindow(w, SW_SHOWMAXIMIZED);
            } else {
                let _ = ShowWindowAsync(w, SW_SHOWMAXIMIZED);
            }
        }
        Transfer::Sent
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn restore_position_across_screens() {
        let left = rect(0., 0., 1920., 1080.);
        let right = rect(1920., 0., 1920., 1080.);
        let r = rect(2081., 164., 1589., 776.);
        let local = relocate(r, right, left, 1., true);
        assert_eq!(local, rect(161., 164., 1589., 776.));
        assert_eq!(relocate(local, left, right, 1., true), r);
        let small = rect(-1366., -100., 1366., 728.);
        assert_eq!(relocate(r, right, small, 1., true), small);
        assert_eq!(relocate(rect(0., 0., 800., 600.), left, small, 1.25, true), rect(-1366., -100., 1000., 728.));
        assert_eq!(relocate(rect(-10., 900., 500., 200.), left, small, 1., false), rect(-1366., 428., 500., 200.));
    }

    // Interactive developer tests. Run only on a two-monitor desktop.
    #[test]
    #[ignore]
    fn desktop_window_roundtrip() {
        unsafe {
            let a = MonitorFromPoint(POINT { x: 0, y: 0 }, MONITOR_DEFAULTTOPRIMARY);
            let b = MonitorFromPoint(POINT { x: display(a).unwrap().rcMonitor.right + 50, y: 100 }, MONITOR_DEFAULTTONULL);
            assert!(!b.0.is_null() && a != b);
            let w = CreateWindowExW(WS_EX_APPWINDOW, w!("STATIC"), w!("Smooth window test"), WS_OVERLAPPEDWINDOW, 50, 100, 360, 245, None, None, None, None).unwrap();
            let _ = ShowWindow(w, SW_SHOWNOACTIVATE);
            assert_eq!(bring(id(w), id_of(a)), Transfer::Here);
            for (i, dest) in [b, a, b, a].into_iter().enumerate() {
                if i == 1 {
                    let _ = ShowWindow(w, SW_SHOWMINNOACTIVE);
                }
                if i == 2 {
                    let _ = ShowWindow(w, SW_SHOWMAXIMIZED);
                }
                if i == 3 {
                    let _ = ShowWindow(w, SW_SHOWMINNOACTIVE);
                }
                assert_eq!(bring(id(w), id_of(dest)), Transfer::Sent);
                assert_eq!(live_monitor(id(w)), id_of(dest), "step {i}");
                assert!(!IsIconic(w).as_bool());
                assert_eq!(IsZoomed(w).as_bool(), i >= 2);
            }
            DestroyWindow(w).unwrap();
        }
    }
    // A different window thread exercises the async placement path used by real apps.
    #[test]
    #[ignore]
    fn async_roundtrip() {
        unsafe {
            let a = MonitorFromPoint(POINT { x: 0, y: 0 }, MONITOR_DEFAULTTOPRIMARY);
            let b = MonitorFromPoint(POINT { x: display(a).unwrap().rcMonitor.right + 50, y: 100 }, MONITOR_DEFAULTTONULL);
            assert!(!b.0.is_null() && a != b);
            let (tx, rx) = std::sync::mpsc::channel();
            let worker = std::thread::spawn(move || {
                let w = CreateWindowExW(WS_EX_APPWINDOW, w!("STATIC"), w!("Smooth display check"), WS_OVERLAPPEDWINDOW, 120, 60, 360, 200, None, None, None, None).unwrap();
                let _ = ShowWindow(w, SW_SHOWNOACTIVATE);
                tx.send(id(w)).unwrap();
                let mut msg = MSG::default();
                while GetMessageW(&mut msg, None, 0, 0).0 > 0 && msg.message != WM_APP + 701 {
                    DispatchMessageW(&msg);
                }
                DestroyWindow(w).unwrap();
            });
            let h = rx.recv_timeout(Duration::from_secs(2)).unwrap();
            let wait = |condition: &dyn Fn() -> bool| {
                for _ in 0..100 {
                    if condition() {
                        return;
                    }
                    std::thread::sleep(Duration::from_millis(5));
                }
                assert!(condition(), "async transfer timed out");
            };
            let w = hwnd(h);
            for (i, dest) in [b, a, b, a].into_iter().enumerate() {
                if i == 1 || i == 3 {
                    let _ = ShowWindowAsync(w, SW_SHOWMINNOACTIVE);
                    wait(&|| IsIconic(w).as_bool());
                }
                if i == 2 {
                    let _ = ShowWindowAsync(w, SW_SHOWMAXIMIZED);
                    wait(&|| IsZoomed(w).as_bool());
                }
                assert_eq!(bring(h, id_of(dest)), Transfer::Sent);
                wait(&|| live_monitor(h) == id_of(dest) && !IsIconic(w).as_bool() && IsZoomed(w).as_bool() == (i >= 2));
            }
            PostMessageW(Some(w), WM_APP + 701, WPARAM(0), LPARAM(0)).unwrap();
            worker.join().unwrap();
        }
    }
    #[test]
    fn no_arbitrary_task_move() {
        assert!(!approved_task_move(0, 1, 1));
        assert!(!approved_task_move(1, 0, 1));
        assert!(!approved_task_move(1, 1, 0));
    }
    #[test]
    #[ignore]
    fn detect_taskmgr() {
        let windows = Lister::default().list(false);
        let (w,_) = windows.iter().find(|(w,_)| task_manager(w.hwnd)).expect("no Task Manager");
        println!("task manager detected, elevated={}, monitor={}", elevated(w.pid), live_monitor(w.hwnd));
        assert!(task_manager(w.hwnd));
    }
}
