//! Run is a regular Smooth popover. Only an explicit submission starts a target.
use crate::app::App;
use crate::jobs::Msg;
use crate::state::{Act, Field, State, What};
use crate::ui::{g, Ctx, Kind, Ui};
use crate::views::{classic::label, topic};
use smooth_core::{edit::TextBox, rect};
use smooth_platform::util;
use windows::core::HSTRING;
use windows::Win32::System::Environment::ExpandEnvironmentStringsW;
use windows::Win32::System::Registry::{HKEY_CURRENT_USER,HKEY_LOCAL_MACHINE};

const PAGE: usize = 6;
const LIMIT: usize = 32;
const FILE: &str = "run-history.dpapi";
const MRU: &str = r"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU";
fn permitted() -> bool {
    util::reg_u32(HKEY_CURRENT_USER,r"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","Start_TrackProgs") != Some(0)
        && [HKEY_CURRENT_USER,HKEY_LOCAL_MACHINE].into_iter().all(|root|
            util::reg_u32(root,r"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer","NoRecentDocsHistory") != Some(1))
}
fn usable(s:&str)->bool {
    !s.trim().is_empty() && s.len()<=32768 && !s.contains(['\r','\n','\0'])
}
fn merge_windows(history:&mut Vec<String>,order:&str,mut read:impl FnMut(char)->Option<String>){
    for slot in order.chars().filter(|c|c.is_ascii_lowercase()).take(26){
        if let Some(text)=read(slot) {
            // Explorer adds a literal backslash and 1 to each RunMRU value.
            let text=text.strip_suffix(r"\1").unwrap_or(&text).trim();
            if usable(text) && !history.iter().any(|old|old==text) { history.push(text.to_owned()); }
        }
    }
}
// Only successful Smooth submissions are saved. Windows RunMRU is read-only.
// DPAPI is scoped to the signed-in user and never requests UI.
fn protect(input:&[u8],save:bool)->Option<Vec<u8>> {
    use windows::Win32::Security::Cryptography::{CRYPT_INTEGER_BLOB,CryptProtectData,CryptUnprotectData,CRYPTPROTECT_UI_FORBIDDEN};
    use windows::Win32::Foundation::{LocalFree,HLOCAL};
    if input.is_empty() || input.len()>8*1024*1024 {return None;}
    let src=CRYPT_INTEGER_BLOB {cbData:input.len() as u32,pbData:input.as_ptr().cast_mut()};
    let mut out=CRYPT_INTEGER_BLOB::default();
    unsafe {
        if save {
            CryptProtectData(&src,windows::core::PCWSTR::null(),None,None,None,CRYPTPROTECT_UI_FORBIDDEN,&mut out).ok()?;
        } else {
            CryptUnprotectData(&src,None,None,None,None,CRYPTPROTECT_UI_FORBIDDEN,&mut out).ok()?;
        }
        if out.pbData.is_null(){return None;}
        let bytes=std::slice::from_raw_parts(out.pbData,out.cbData as usize).to_vec();
        let _=LocalFree(Some(HLOCAL(out.pbData.cast())));
        Some(bytes)
    }
}
fn read_entries(path:&std::path::Path)->Option<Vec<String>> {
    if std::fs::metadata(path).ok()?.len()>8*1024*1024 {return None;}
    let entries:Vec<String>=serde_json::from_slice(&protect(&std::fs::read(path).ok()?,false)?).ok()?;
    Some(entries.into_iter().filter(|s|usable(s)).take(LIMIT).collect())
}
fn write_entries(path:&std::path::Path,entries:&[String])->Option<()> {
    let bytes=protect(&serde_json::to_vec(entries).ok()?,true)?;
    smooth_core::store::write_atomic(path,&bytes).ok()
}

#[derive(Default)]
pub struct RunBox {
    pub history: Vec<String>,
    saved: Vec<String>,
    pub page: usize,
    pub confirm_clear: bool,
    blocked: bool,
    save_failed: bool,
    pub selected: Option<usize>,
    pub expanded: bool,
    pub failed: bool,
    pub busy: bool,
}
impl RunBox {
    pub fn refresh(&mut self,enabled:bool) {
        self.page=0;
        self.confirm_clear=false;
        self.blocked=!enabled || !permitted();
        self.history.clear();
        self.saved.clear();
        if self.blocked{return;}
        let path=crate::app::file(FILE);
        self.save_failed=false;
        if path.exists(){
            if let Some(entries)=read_entries(&path){self.saved=entries;}
            else {self.save_failed=true;}
        }
        self.history.clone_from(&self.saved);
        if let Some(order)=util::reg_text(HKEY_CURRENT_USER,MRU,"MRUList"){
            merge_windows(&mut self.history,&order,|c|util::reg_text(HKEY_CURRENT_USER,MRU,&c.to_string()));
        }
    }
    fn remember(&mut self,text:String){
        self.saved.retain(|old|old!=&text);
        self.saved.insert(0,text);
        self.saved.truncate(LIMIT);
    }
    pub fn record(&mut self,text:String,enabled:bool){
        if !enabled||self.blocked||self.save_failed||!usable(&text)||!permitted(){return;}
        self.remember(text.trim().to_owned());
        self.save_failed=write_entries(&crate::app::file(FILE),&self.saved).is_none();
    }
    pub fn clear_saved(&mut self,enabled:bool){
        let path=crate::app::file(FILE);
        if path.exists() && std::fs::remove_file(path).is_err(){
            self.save_failed=true;self.confirm_clear=false;return;
        }
        self.refresh(enabled);
    }
    pub fn last_page(&self)->usize{self.history.len().saturating_sub(1)/PAGE}
}

impl App {
    pub fn fill_run(&mut self, text: &str) {
        self.focus = None;
        self.set_field(Some(Field::Run));
        let mut entry = TextBox::new(text);
        entry.select_all();
        self.st.drafts.insert(Field::Run, entry);
        self.st.run_box.expanded = false;
        self.st.run_box.failed = false;
        self.dirty |= topic::EDIT | topic::VIEW;
    }
    pub fn recall_run(&mut self, index: usize) {
        if let Some(text) = self.st.run_box.history.get(index).cloned() {
            self.fill_run(&text);
            self.st.run_box.selected = Some(index);
        }
    }
    pub fn browse_run(&mut self) {
        let Some(panel) = self.shown.panel.as_ref().filter(|p| p.what == What::Run) else { return };
        let (m, origin) = (panel.monitor, panel.from);
        let draft = self.st.draft(Field::Run).to_owned();
        let tx = self.link.clone();
        self.close(false);
        util::thread("run-browse", move || {
            let chosen = crate::pick::run_file().map(|p| format!("\"{p}\"")).unwrap_or(draft);
            tx.send(Msg::RunPicked(m, origin, chosen));
        });
    }
    pub fn execute_run(&mut self, text: String) {
        if self.st.run_box.busy || text.trim().is_empty() {
            return;
        }
        let Some(panel) = self.shown.panel.as_ref().filter(|p| p.what == What::Run) else { return };
        let (m, origin) = (panel.monitor, panel.from);
        let tx = self.link.clone();
        self.st.run_box.busy = true;
        self.expect();
        self.close(false);
        util::thread("run-open", move || {
            let ok = split_target(&text).is_some_and(|(program, args)| util::run(&program, &args, false));
            tx.send(Msg::RunResult(m, origin, text, ok));
        });
    }
}

fn expand(raw: &str) -> Option<String> {
    if !raw.contains('%') {
        return Some(raw.to_owned());
    }
    let mut buf = vec![0u16; 32768];
    let count = unsafe { ExpandEnvironmentStringsW(&HSTRING::from(raw), Some(&mut buf)) } as usize;
    if count == 0 || count > buf.len() {
        return None;
    }
    String::from_utf16(&buf[..count - 1]).ok()
}

// Keep arguments verbatim. Do not route normal programs, files or URLs through cmd.
fn split_target(line: &str) -> Option<(String, String)> {
    if line.contains(['\n', '\r', '\0']) {
        return None;
    }
    let raw = line.trim();
    if raw.is_empty() {
        return None;
    }
    let (target, args) = if let Some(quoted) = raw.strip_prefix('"') {
        let (path, rest) = quoted.split_once('"')?;
        if path.is_empty() || !rest.is_empty() && !rest.starts_with(char::is_whitespace) {
            return None;
        }
        (expand(path)?, expand(rest.trim_start())?)
    } else {
        let full = expand(raw)?;
        if full.contains("://") && !full.split("://").next()?.contains(char::is_whitespace)
            || full.starts_with("shell:")
            || full.starts_with("ms-settings:")
            || std::path::Path::new(&full).exists()
        {
            (full, String::new())
        } else if let Some((name, rest)) = raw.split_once(char::is_whitespace) {
            // Never guess the executable from the first word of a path with spaces.
            if (name.contains('\\') || name.contains('/')) && !std::path::Path::new(&expand(name)?).is_file() {
                return None;
            }
            (expand(name)?, expand(rest.trim_start())?)
        } else {
            (full, String::new())
        }
    };
    (!target.trim().is_empty() && !target.contains('"')).then_some((target, args))
}

const BASE: f32 = 192.;
const ROW: f32 = 34.;
pub fn size(st: &State, ctx: Ctx) -> (f32, f32) {
    let n = if st.run_box.expanded { st.run_box.history.len().clamp(1,PAGE)+1 } else { 0 };
    (472.0f32.min(ctx.w - 24.), BASE + ROW * n as f32)
}
pub fn draw(ui: &mut Ui) {
    let a = ui.p.area();
    let (c, st) = (ui.c, ui.st);
    let b = &st.run_box;
    let w = a.w;
    let badge = rect(20., 20., 40., 40.);
    ui.p.fill(badge, 13., c.accent.alpha(0.19));
    ui.p.icon(g::WINDOW, badge, 20., c.accent);
    ui.text(label("Run", "ファイル名を指定して実行"), rect(73., 17., w - 138., 25.), 16., 600, c.text);
    let hint = if b.failed {
        label("Check the name or path and try again.", "開けませんでした。名前やパスを確認してください")
    } else {
        label("Enter a program, folder, file or URL", "アプリ名、フォルダー、ファイルのパス、URL を入力")
    };
    ui.text(hint, rect(73., 42., w - 125., 20.), 12., 400, if b.failed { c.accent } else { c.dim });
    ui.icon_button(rect(w - 50., 18., 32., 32.), g::CLOSE, label("Close", "閉じる"), Act::Close);
    let input = rect(20., 77., w - 40., 44.);
    let on=st.field==Some(Field::Run);
    if on {ui.p.fill(input.inset(-1.5,-1.5),15.5,c.accent.alpha(0.66));}
    ui.p.fill(input,14.,if on{c.raised}else{c.well});
    let mut field=input;
    let toggle=field.cut_left(44.);
    ui.icon_button(toggle,if b.expanded{g::DOWN}else{g::RIGHT},label("Recent entries","入力履歴"),Act::RunHistory);
    let placeholder=label("Name or path","名前またはパス");
    let spot=ui.spot(field,placeholder,12.,Act::Field(Field::Run));
    spot.role=crate::ui::Role::Field;
    spot.glow=None;
    field.w-=12.;
    ui.edit(field,Field::Run,placeholder,14.);
    if b.expanded {
        let page=b.page.min(b.last_page());
        let first=page*PAGE;
        let title=if b.save_failed{"履歴を保存できません"}else if b.confirm_clear{"Smooth の履歴のみ削除"}else{"入力履歴"};
        ui.text(title,rect(26.,127.,153.,ROW),12.,600,c.dim);
        if !b.saved.is_empty()||b.save_failed{
            let clear=rect(179.,130.,118.,27.);
            let text=if b.confirm_clear{"削除する"}else{"Smooth 履歴を消去"};
            ui.center(text,clear,12.,400,c.dim);
            ui.spot(clear,text,10.,Act::ForgetRuns);
        }
        if b.last_page()>0{
            ui.icon_button(rect(w-151.,128.,32.,32.),g::LEFT,"前の履歴",Act::RunPage(if page==0{b.last_page()}else{page-1}));
            ui.center(&format!("{} / {}",page+1,b.last_page()+1),rect(w-119.,127.,62.,ROW),12.,500,c.dim);
            ui.icon_button(rect(w-57.,128.,32.,32.),g::RIGHT,"次の履歴",Act::RunPage((page+1)%(b.last_page()+1)));
        }
        if b.history.is_empty(){
            ui.text(if b.blocked{"履歴の記録がオフです"}else{"実行したコマンドはまだありません"},rect(26.,163.,w-52.,ROW),13.,400,c.dim);
        }
        for (i,text) in b.history.iter().enumerate().skip(first).take(PAGE) {
            let r = rect(20., 163. + ROW * (i-first) as f32, w - 40., ROW - 2.);
            ui.p.icon(g::CLOCK, rect(r.x + 8., r.y, 20., r.h), 13., c.dim);
            ui.text(text, rect(r.x + 36., r.y, r.w - 50., r.h), 13., 400, c.text);
            ui.spot(r, text, 10., Act::RecallRun(i));
        }
    }
    let y = a.h - 56.;
    ui.button(rect(20., y, 89., 36.), Some(g::FOLDER), label("Browse", "参照"), Kind::Normal, Act::BrowseRun);
    ui.button(rect(w - 222., y, 100., 36.), None, label("Cancel", "キャンセル"), Kind::Normal, Act::Close);
    let ready = !b.busy && !st.draft(Field::Run).trim().is_empty();
    let ok = rect(w - 114., y, 94., 36.);
    if ready {
        ui.button(ok, Some(g::RIGHT), label("Run", "実行"), Kind::Primary, Act::Submit(Field::Run));
    } else {
        ui.p.fill(ok, 14., c.accent.alpha(0.19));
        ui.center(label("Run", "実行"), ok, 13., 600, c.dim);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn run_parses_paths_args_and_urls_without_launching() {
        let split = |t| split_target(t).unwrap();
        assert_eq!(split("notepad  \"a b.txt\""), ("notepad".to_owned(), "\"a b.txt\"".to_owned()));
        assert_eq!(split("\"D:\\日本 語\\play.cmd\" --test").0, "D:\\日本 語\\play.cmd");
        assert_eq!(split("https://example.org/a%20b?v=1&x=2").1, "");
        assert_eq!(split("ms-settings:display").0, "ms-settings:display");
        assert_eq!(split("%SystemRoot%").0, std::env::var("SystemRoot").unwrap());
        for s in ["", "   ", "\"broken", "\"\"", "a\nb", "a\0b", "\"a\"b"] {
            assert!(split_target(s).is_none());
        }
    }
    #[test]
    fn run_history_keeps_windows_separate_and_pages() {
        let mut b = RunBox::default();
        for i in 0..10 {
            b.remember(format!("file{i}"));
        }
        b.remember("file7".into());
        assert_eq!(&b.saved[..5], ["file7", "file9", "file8", "file6", "file5"]);
        b.history.clone_from(&b.saved);
        merge_windows(&mut b.history,"cbac",|c|Some(match c{'b'=>r"file7\1",'a'=>"bad\nentry",_=>r"C:\日本 語\a.cmd\1"}.into()));
        assert_eq!(b.history.len(),11);
        assert_eq!(b.history[10],r"C:\日本 語\a.cmd");
        assert_eq!(b.saved.len(),10);
        assert_eq!(b.last_page(),1);
        assert!(RunBox::default().history.is_empty());
    }
    #[test]
    fn encrypted_run_round_trip(){
        let path=std::env::temp_dir().join(format!("smooth-run-{}-{}.test",std::process::id(),util::now()));
        assert!(!path.exists());
        let commands=vec!["notepad.exe".to_string(),r"%USERPROFILE%\フォルダー".into()];
        write_entries(&path,&commands).unwrap();
        let stored=std::fs::read(&path).unwrap();
        let loaded=read_entries(&path);
        std::fs::remove_file(&path).unwrap();
        assert!(!stored.windows(11).any(|w|w==b"notepad.exe"));
        assert_eq!(loaded,Some(commands));
    }
}
