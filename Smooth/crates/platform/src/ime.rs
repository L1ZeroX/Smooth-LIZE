//! Only query the focused input context. No text, composition or clipboard access.
use crate::util::{hwnd, id};
use windows::Win32::Foundation::*;
use windows::Win32::UI::Input::{Ime::ImmGetDefaultIMEWnd, KeyboardAndMouse::GetKeyboardLayout};
use windows::Win32::UI::WindowsAndMessaging::*;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Mode {
    Hira,
    Kata,
    Wide,
    NarrowKata,
    Ascii,
}
impl Mode {
    pub const ALL: [Self; 5] = [Self::Hira, Self::Kata, Self::Wide, Self::NarrowKata, Self::Ascii];
    pub fn mark(self) -> &'static str {
        match self {
            Self::Hira => "あ",
            Self::Kata => "カ",
            Self::Wide => "Ａ",
            Self::NarrowKata => "ｶ",
            Self::Ascii => "A",
        }
    }
    pub fn label(self) -> &'static str {
        match self {
            Self::Hira => "ひらがな",
            Self::Kata => "全角カタカナ",
            Self::Wide => "全角英数字",
            Self::NarrowKata => "半角カタカナ",
            Self::Ascii => "半角英数字",
        }
    }
    fn read(open: bool, flags: usize) -> Self {
        if !open {
            return Self::Ascii;
        }
        match flags & 11 {
            11 => Self::Kata,
            3 => Self::NarrowKata,
            8 | 10 => Self::Wide,
            1 | 9 => Self::Hira,
            _ => Self::Ascii,
        }
    }
    fn bits(self, previous: usize) -> usize {
        // Preserve roman/kana input, symbol conversion and other independent settings.
        (previous & !11)
            | match self {
                Self::Hira => 9,
                Self::Kata => 11,
                Self::Wide => 8,
                Self::NarrowKata => 3,
                Self::Ascii => 0,
            }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Target {
    pub window: isize,
    focus: isize,
    thread: u32,
    pid: u32,
    ime: isize,
}
pub fn target() -> Option<Target> {
    unsafe {
        let window = GetForegroundWindow();
        if window.is_invalid() {
            return None;
        }
        let mut info = GUITHREADINFO { cbSize: size_of::<GUITHREADINFO>() as u32, ..Default::default() };
        GetGUIThreadInfo(0, &mut info).ok()?;
        let focus = info.hwndFocus;
        if focus.is_invalid() || info.hwndActive != window {
            return None;
        }
        let mut pid = 0;
        let thread = GetWindowThreadProcessId(focus, Some(&mut pid));
        if thread == 0 || (GetKeyboardLayout(thread).0 as usize & 0x3ff) != 0x11 {
            return None;
        }
        let ime = ImmGetDefaultIMEWnd(focus);
        if ime.is_invalid() {
            return None;
        }
        Some(Target { window: id(window), focus: id(focus), thread, pid, ime: id(ime) })
    }
}
impl Target {
    fn control(self, code: usize, value: usize) -> Option<usize> {
        if target() != Some(self) {
            return None;
        }
        let mut out = 0;
        let sent = unsafe { SendMessageTimeoutW(hwnd(self.ime), WM_IME_CONTROL, WPARAM(code), LPARAM(value as isize), SMTO_ABORTIFHUNG | SMTO_BLOCK | SMTO_ERRORONEXIT, 65, Some(&mut out)) };
        (sent.0 != 0).then_some(out)
    }
    pub fn mode(self) -> Option<Mode> {
        let open = self.control(5, 0)? != 0;
        Some(Mode::read(open, if open { self.control(1, 0)? } else { 0 }))
    }
    pub fn apply(self, choice: Option<Mode>) -> bool {
        use std::{thread::sleep, time::Duration};
        // Wait for the previous editor to regain focus. Reject a changed tab or app.
        for _ in 0..12 {
            if target() == Some(self) && !crate::keys::busy() {
                break;
            }
            sleep(Duration::from_millis(15));
        }
        if target() != Some(self) {
            return false;
        }
        let Some(mode) = choice else { return crate::keys::ime_options() };
        let Some(old) = self.mode() else { return false };
        if old == mode {
            return true;
        }
        if !self.set(mode) {
            return false;
        }
        for _ in 0..4 {
            sleep(Duration::from_millis(30));
            if self.mode() == Some(mode) {
                return true;
            }
        }
        if self.mode().is_some() {
            self.set(old);
        }
        false
    }
    fn set(self, mode: Mode) -> bool {
        if mode == Mode::Ascii {
            return self.control(6, 0).is_some();
        }
        if self.control(5, 0) == Some(0) {
            if self.control(6, 1).is_none() {
                return false;
            }
            std::thread::sleep(std::time::Duration::from_millis(25));
        }
        let Some(previous) = self.control(1, 0) else { return false };
        self.control(2, mode.bits(previous)).is_some()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn ime_modes_and_roman_flag() {
        for (mode, bits) in Mode::ALL.into_iter().zip([9, 11, 8, 3, 0]) {
            for other in [0, 16, 0x410] {
                assert_eq!(mode.bits(other | 11), other | bits);
                assert_eq!(Mode::read(true, other | bits), mode);
                assert_eq!(Mode::read(false, other | bits), Mode::Ascii);
            }
        }
    }
}
