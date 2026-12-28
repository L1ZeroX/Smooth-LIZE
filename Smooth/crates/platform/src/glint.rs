//! Use the installed Glint folder verb. Never register shell extensions, change
//! the File/Open picker, replace explorer.exe, or take another manager's verb.
use crate::util::{reg_delete, reg_keys, reg_set_text, reg_text, run};
use std::path::PathBuf;
use windows::core::HSTRING;
use windows::Win32::System::Registry::*;
use windows::Win32::UI::Shell::{SHChangeNotify, SHCNE_ASSOCCHANGED, SHCNF_IDLIST};
const SHELL: &str = r"Software\Classes\Directory\shell";
const WIN_E: &str = r"Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow\command";

fn installed() -> Option<String> {
    let path = PathBuf::from(std::env::var_os("LOCALAPPDATA")?).join("Glint").join("Glint.exe");
    path.is_file().then(|| path.to_string_lossy().into_owned())
}
fn read(path: &str, name: &str) -> Option<String> {
    reg_text(HKEY_CURRENT_USER, path, name)
}
fn command(exe: &str) -> String {
    format!("\"{exe}\" \"%V\"")
}
fn owned(shell: &str, exe: &str) -> bool {
    read(&format!(r"{shell}\Glint\command"), "").is_some_and(|s| s.eq_ignore_ascii_case(&command(exe)))
}
fn selected(shell: &str) -> bool {
    read(shell, "").is_some_and(|s| s.eq_ignore_ascii_case("Glint"))
}
pub fn enabled() -> bool { selected(SHELL) }
pub fn is_installed() -> bool { installed().is_some() }
pub fn available() -> bool { installed().is_some_and(|p| owned(SHELL, &p)) }

// Restore only values belonging to this installation. Delete empty keys only.
fn clear_explore(shell: &str, exe: &str) {
    let path = format!(r"{shell}\explore");
    let child = format!(r"{path}\command");
    if !read(&child,"").is_some_and(|s| s.eq_ignore_ascii_case(&command(exe))) { return; }
    reg_delete(HKEY_CURRENT_USER, &child, "");
    if read(&path,"ProgrammaticAccessOnly").as_deref() == Some("") {
        reg_delete(HKEY_CURRENT_USER, &path, "ProgrammaticAccessOnly");
    }
    for p in [child,path] {
        unsafe {
            let mut key = HKEY::default();
            let name = HSTRING::from(&p);
            if RegOpenKeyExW(HKEY_CURRENT_USER,&name,None,KEY_READ,&mut key).is_err(){continue;}
            let mut count = 1;
            let ok = RegQueryInfoKeyW(key,None,None,None,None,None,None,Some(&mut count),None,None,None,None).is_ok();
            let _ = RegCloseKey(key);
            if ok && count == 0 { let _ = RegDeleteKeyW(HKEY_CURRENT_USER,&name); }
        }
    }
}
fn change(shell: &str, exe: &str, on: bool) -> bool {
    if !owned(shell,exe) { return false; }
    if on == selected(shell) { return true; }
    let verb = format!(r"{shell}\Glint");
    let path = format!(r"{shell}\explore");
    let put = |k: &str,n: &str,s: &str| reg_set_text(HKEY_CURRENT_USER,k,n,s).is_ok();
    if on {
        // Only take the stock empty/default/open case, preserving an explicit value.
        let old = read(shell,"");
        if old.as_deref().is_some_and(|v| !v.is_empty() && !v.eq_ignore_ascii_case("open"))
            || read(&verb,"PreviousDefault").is_some() { return false; }
        if let Some(ref v) = old {
            if !put(&verb,"PreviousDefault",v) { return false; }
        }
        let fresh = !reg_keys(HKEY_CURRENT_USER,shell).iter().any(|k|k.eq_ignore_ascii_case("explore"));
        if fresh && (!put(&format!(r"{path}\command"),"",&command(exe)) || !put(&path,"ProgrammaticAccessOnly","")) {
            clear_explore(shell,exe);
            reg_delete(HKEY_CURRENT_USER,&verb,"PreviousDefault");
            return false;
        }
        if !put(shell,"","Glint") {
            if fresh { clear_explore(shell,exe); }
            reg_delete(HKEY_CURRENT_USER,&verb,"PreviousDefault");
            return false;
        }
    } else {
        if let Some(prev) = read(&verb,"PreviousDefault") {
            if !prev.is_empty() && !prev.eq_ignore_ascii_case("open") { return false; }
            if !put(shell,"",&prev) { return false; }
        } else {
            reg_delete(HKEY_CURRENT_USER,shell,"");
        }
        if selected(shell) { return false; }
        reg_delete(HKEY_CURRENT_USER,&verb,"PreviousDefault");
        clear_explore(shell,exe);
    }
    selected(shell) == on
}
pub fn set_default(on: bool) -> bool {
    let ok = installed().is_some_and(|exe| change(SHELL,&exe,on));
    if ok { unsafe { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, None, None); } }
    ok
}
pub fn win_e() -> bool {
    installed().is_some_and(|exe| {
        read(WIN_E,"").is_some_and(|cmd|cmd.eq_ignore_ascii_case(&format!("\"{exe}\" \"this-pc:\"")))
            && run(&exe,"this-pc:",false)
    })
}
pub fn place(target: &str) -> bool {
    let arg = match target {
        "shell:MyComputerFolder" => "this-pc:",
        "shell:Personal" | "shell:My Pictures" | "shell:My Music" | "shell:Downloads" | "shell:Profile" => target,
        _ if std::path::Path::new(target).is_absolute() && !target.contains('"') && std::path::Path::new(target).is_dir()=>target,
        _ => return false,
    };
    enabled() && installed().is_some_and(|exe| owned(SHELL,&exe) && run(&exe,&format!("\"{arg}\""),false))
}
pub fn reveal(path: &str) -> bool {
    enabled() && std::path::Path::new(path).is_absolute() && !path.contains('"')
        && installed().is_some_and(|exe| owned(SHELL,&exe) && run(&exe, &format!("/select,\"{path}\""),false))
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn reversible_and_scoped_to_glint() {
        let root = format!(r"Software\Smooth\FolderTest-{}-{}",std::process::id(),crate::util::local_now());
        let exe = r"C:\Folder Test\Glint.exe";
        let put = |key: &str,s: &str| reg_set_text(HKEY_CURRENT_USER,key,"",s).unwrap();
        assert!(!change(&root,exe,true));
        put(&format!(r"{root}\Glint\command"),&command(exe));
        assert!(change(&root,exe,true));
        assert!(change(&root,exe,true));
        assert_eq!(read(&format!(r"{root}\explore\command"),""), Some(command(exe)));
        assert!(change(&root,exe,false));
        assert_eq!(read(&root,""),None);
        assert_eq!(reg_keys(HKEY_CURRENT_USER,&root),vec!["Glint"]);
        put(&root,"open");
        let other = format!(r"{root}\explore\command");
        put(&other,"custom");
        assert!(change(&root,exe,true) && change(&root,exe,false));
        assert_eq!(read(&other,"").as_deref(), Some("custom"));
        assert_eq!(read(&root,"").as_deref(),Some("open"));
        put(&root,"other");
        assert!(!change(&root,exe,true));
        assert_eq!(read(&root,"").as_deref(),Some("other"));
        crate::util::reg_delete_tree(HKEY_CURRENT_USER,&root);
    }
}

// Glint's external gettext catalog loader requires a supported locale filename.
// Use the single-form zh-CN stem for Japanese. Never replace a custom override.
const JA: &[u8] = include_bytes!("glint-ja.po");
const LANGUAGE: &str = "GLINT_LANGUAGE";
const USER_ENV: &str = "Environment";

fn japanese_path() -> Option<PathBuf> {
    Some(PathBuf::from(std::env::var_os("LOCALAPPDATA")?)
        .join("Glint-JA").join("Smooth-LIZE-1.1.0").join("zh-CN.po"))
}
fn our_choice(key: &str, path: &std::path::Path) -> bool {
    read(key, LANGUAGE).is_some_and(|s| s.eq_ignore_ascii_case(&path.to_string_lossy()))
}
pub fn japanese() -> bool {
    japanese_path().is_some_and(|p| our_choice(USER_ENV, &p) && p.is_file())
}
pub fn other_language() -> bool {
    read(USER_ENV, LANGUAGE).is_some() && !japanese_path().is_some_and(|p| our_choice(USER_ENV,&p))
}
fn select_catalog(key: &str, path: &std::path::Path, on: bool) -> Result<(), &'static str> {
    use std::fs;
    use std::io::Write;
    const IN_USE: &str = "別の言語設定があるため、そのままにしました。";
    const DISK: &str = "翻訳ファイルを保存できませんでした。";
    const SETTINGS: &str = "ユーザーの言語設定を変更できませんでした。";
    if crate::util::reg_bytes(HKEY_CURRENT_USER, key, LANGUAGE).is_some() && !our_choice(key,path) {
        return Err(IN_USE);
    }
    if on {
        fs::create_dir_all(path.parent().ok_or(DISK)?).map_err(|_| DISK)?;
        match fs::OpenOptions::new().write(true).create_new(true).open(path) {
            Ok(mut out) => {
                if out.write_all(JA).and_then(|_| out.sync_all()).is_err() {
                    drop(out);
                    let _ = fs::remove_file(path);
                    return Err(DISK);
                }
            }
            Err(e) if e.kind()==std::io::ErrorKind::AlreadyExists => {
                if fs::metadata(path).map_err(|_| DISK)?.len()!=JA.len() as u64 || fs::read(path).map_err(|_| DISK)?!=JA {
                    return Err("同じ場所に別の翻訳ファイルがあります。上書きしませんでした。");
                }
            }
            Err(_) => return Err(DISK),
        }
        if read(key,LANGUAGE).is_some() && !our_choice(key,path) {return Err(IN_USE);}
        reg_set_text(HKEY_CURRENT_USER,key,LANGUAGE,path.to_str().ok_or(DISK)?).map_err(|_| SETTINGS)?;
        if !our_choice(key,path) {return Err(SETTINGS);}
    } else if our_choice(key,path) {
        reg_delete(HKEY_CURRENT_USER,key,LANGUAGE);
        if read(key,LANGUAGE).is_some() {return Err(SETTINGS);}
    }
    Ok(())
}
pub fn set_japanese(on: bool) -> Result<(), &'static str> {
    use windows::core::w;
    use windows::Win32::Foundation::{LPARAM, WPARAM};
    use windows::Win32::UI::WindowsAndMessaging::*;
    if on && !is_installed() {return Err("先に Glint をインストールしてください。");}
    select_catalog(USER_ENV, &japanese_path().ok_or("翻訳の保存先が見つかりません。")?, on)?;
    // Notify Explorer in the background. Do not close any Glint windows.
    std::thread::spawn(|| unsafe {
        let _ = SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, WPARAM(0),
            LPARAM(w!("Environment").as_ptr() as isize), SMTO_ABORTIFHUNG, 300, None);
    });
    Ok(())
}

#[cfg(test)]
mod japanese_tests {
    use super::*;
    #[test]
    fn isolated_catalog_round_trip() {
        let id = format!("Smooth-Glint-JA-{}-{}", std::process::id(),crate::util::local_now());
        let key = format!(r"Software\Smooth\{id}");
        let dir = std::env::temp_dir().join(&id);
        let path = dir.join("zh-CN.po");
        assert!(!path.exists() && read(&key,LANGUAGE).is_none());
        select_catalog(&key,&path,true).unwrap();
        assert!(our_choice(&key,&path));
        assert_eq!(std::fs::read(&path).unwrap(),JA);
        let text=std::str::from_utf8(JA).unwrap();
        assert_eq!(text.matches("\nmsgid ").count(),4727);
        assert!(text.contains("Win+EでGlintを開く"));
        select_catalog(&key,&path,true).unwrap();
        select_catalog(&key,&path,false).unwrap();
        assert_eq!(read(&key,LANGUAGE),None);
        reg_set_text(HKEY_CURRENT_USER,&key,LANGUAGE,"other.po").unwrap();
        for on in [true,false] {assert!(select_catalog(&key,&path,on).is_err());}
        assert_eq!(read(&key,LANGUAGE).as_deref(),Some("other.po"));
        crate::util::reg_delete_tree(HKEY_CURRENT_USER,&key);
        std::fs::write(&path,b"mine").unwrap();
        assert!(select_catalog(&key,&path,true).is_err());
        assert_eq!(std::fs::read(&path).unwrap(),b"mine");
        std::fs::remove_file(&path).unwrap();
        std::fs::remove_dir(&dir).unwrap();
    }
}
