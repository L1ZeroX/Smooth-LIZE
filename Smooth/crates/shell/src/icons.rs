//! Where pictures come from. A key is an app id, a path, or one of these prefixes.
use smooth_platform::image::Pixels;
use smooth_platform::{apps, image, wins};
use std::sync::atomic::{AtomicI32, Ordering::Relaxed};

/// Pixels of an app icon; depends on how fine the screens are.
pub static SIZE: AtomicI32 = AtomicI32::new(64);

/// Pictures that came with notifications.
pub const FACE: &str = "face:";

/// Decoded on the existing icon worker, once per session. Only the current profile.
pub const CLASSIC_FACE: &str = "classic:user-picture";
fn account_picture() -> Option<Pixels> {
    use windows::Win32::System::Registry::HKEY_LOCAL_MACHINE as HKLM;
    use smooth_platform::util::{reg_keys,reg_text};
    const PROFILES: &str = r"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
    let profile = std::env::var("USERPROFILE").ok()?;
    let sid = reg_keys(HKLM, PROFILES).into_iter().find(|sid| {
        reg_text(HKLM,&format!(r"{PROFILES}\{sid}"),"ProfileImagePath")
            .is_some_and(|p| p.eq_ignore_ascii_case(&profile))
    })?;
    let key = format!(r"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}");
    ["Image192","Image96","Image240","Image64"].iter().find_map(|size| {
        let path = reg_text(HKLM,&key,size)?;
        if path.as_bytes().get(1..3) != Some(b":\\") { return None; }
        image::load(&path,128).ok()
    })
}

/// Pictures to look at closely: only a few of them are kept.
pub const BIG: &str = "big:";

/// Slow; runs on a worker thread. `window` is one of the app's, if it has any.
pub fn load(key: &str, window: Option<isize>) -> Option<Pixels> {
    if key == CLASSIC_FACE {
        return account_picture();
    }
    if let Some(p) = key.strip_prefix("preview:") {
        return apps::preview(p, 256);
    }
    if let Some(p) = key.strip_prefix(BIG) {
        return image::load(p, crate::jobs::BIG).ok().or_else(|| apps::preview(p, 256));
    }
    if let Some(p) = key.strip_prefix("wall:") {
        return image::load(p, 280).ok();
    }
    if let Some(p) = key.strip_prefix(FACE) {
        return image::load(p, 128).ok();
    }
    if key.starts_with("tray:") || key.is_empty() {
        return None;
    }
    let ext = std::path::Path::new(key).extension().map(|e| e.to_string_lossy().to_lowercase()).unwrap_or_default();
    // An icon chosen by the user.
    if key.contains(":\\") && ["png", "jpg", "jpeg", "ico", "webp", "bmp"].contains(&ext.as_str()) {
        return image::load(key, 96).ok();
    }
    // Without an icon in the program Windows would only give a blank one.
    let own = window.filter(|_| ext == "exe" && !apps::has_icon(key)).and_then(wins::icon);
    own.or_else(|| apps::icon(key, SIZE.load(Relaxed))).or_else(|| apps::sender_icon(key))
}
