//! Classic Start. Keep the panel, text editor, icon cache and scroll physics native.
//! Sliding highlight reference: https://motion-primitives.com/docs/animated-background
use crate::{start_lift, state::*, ui::*};
use smooth_core::{
    i18n::{language_code, tr},
    rect, Rect,
};

pub fn label(en: &'static str, ja: &'static str) -> &'static str {
    if language_code() == "ja" {
        ja
    } else {
        en
    }
}

const ROW: f32 = 40.;
const GAP: f32 = 9.;
const FOOT: f32 = 56.;
const NAV: f32 = 36.;
const PAD: f32 = 13.;

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn classic_icons_follow_the_glass_theme() {
        let transparent = [0, 0, 0, 0];
        let snow = [255, 255, 255, 255];
        let ink = [10, 10, 10, 250];
        assert!(!needs_backplate(&transparent, false));
        assert!(needs_backplate(&snow, false));
        assert!(!needs_backplate(&snow, true));
        assert!(needs_backplate(&ink, true));
        assert!(!needs_backplate(&ink, false));
        assert!(!needs_backplate(&[15, 100, 180, 255], true));
    }
    fn fixture() -> State {
        let mut st = State::new(Default::default(), smooth_platform::util::SystemLook { dark: true, transparency: true, animations: true, h24: true, language: "ja", accent: None });
        st.cfg.search.classic_start = true;
        st.apps = (0..16).map(|n| smooth_platform::apps::App { id: format!("app{n}"), name: format!("Program {n}"), ..Default::default() }).collect();
        st.cfg.bar.start_pins = Some(smooth_core::start::StartPins::from_bar(&st.apps.iter().take(8).map(|a| a.id.clone()).collect::<Vec<_>>()));
        st
    }
    #[test]
    fn assistants_are_independent() {
        let mut st = fixture();
        for mask in 0u8..8 {
            st.cfg.search.start_chatgpt = mask & 1 != 0;
            st.cfg.search.start_claude = mask & 2 != 0;
            st.cfg.search.start_gemini = mask & 4 != 0;
            let selected = providers(&st);
            assert_eq!(selected.iter().filter(|(on,_,_)|*on).count(),mask.count_ones() as usize);
            for (i,(on,_,url)) in selected.into_iter().enumerate() {
                assert_eq!(on,(mask & (1<<i)) != 0);
                assert!(url.starts_with("https://"));
            }
        }
    }
    #[test]
    fn start_icon_layers_follow_focus_and_release() -> windows::core::Result<()> {
        use crate::{start_lift::Pool, surface::Cx};
        use smooth_compose::{parts::Lens, Gfx};
        use windows::Win32::System::WinRT::*;
        unsafe {
            RoInitialize(RO_INIT_SINGLETHREADED)?;
        }
        let _queue = unsafe {
            CreateDispatcherQueueController(DispatcherQueueOptions { dwSize: std::mem::size_of::<DispatcherQueueOptions>() as u32, threadType: DQTYPE_THREAD_CURRENT, apartmentType: DQTAT_COM_STA })?
        };
        let gfx = Gfx::new()?;
        let host = gfx.compositor.CreateContainerVisual()?;
        let st = fixture();
        let lens = Lens::new(&gfx)?;
        let ctx = Ctx { monitor: 0, apps: 12, w: 1920., h: 1080. };
        let cx = Cx { gfx: &gfx, st: &st, motion: Default::default(), ctx, scale: 1., lens: &lens };
        let layer = gfx.layer()?;
        for list in [false, true] {
            let mut out = Out::default();
            layer.paint(568., 624., 1., |p| {
                let mut ui = Ui::new(p, &st, ctx);
                ui.lift_band = Some((0., 624.));
                if list {
                    body(&mut ui)
                } else {
                    draw(&mut ui)
                }
                out = ui.out;
            })?;
            assert!(out.lifts.len() >= 8);
            if !list {
                let i = out.spots.iter().position(|s| matches!(&s.act, Act::RunDialog)).unwrap();
                assert!(matches!(&out.spots[i - 1].act, Act::Open(What::Settings(Page::Search))));
            }
            let mut pool = Pool::default();
            pool.sync(&cx, &host, &out.lifts)?;
            for i in 0..out.spots.len() {
                pool.select(&cx, Some(i))?;
                pool.press(&cx, i, true)?;
                pool.press(&cx, i, false)?;
            }
            pool.select(&cx, None)?;
            pool.sync(&cx, &host, &out.lifts)?;
            assert_eq!(host.Children()?.Count()? as usize, out.lifts.len());
            pool.sync(&cx, &host, &[])?;
            assert_eq!(host.Children()?.Count()?, 0);
        }
        Ok(())
    }
    #[test]
    fn classic_pins_and_frequent_are_distinct_and_recent_is_respected() {
        let mut st = fixture();
        let today = st.today();
        for (id, seconds) in [("app1", 40), ("app9", 8), ("app10", 34), ("app11", 4), ("gone", 99)] {
            st.screen.add(today, id, seconds);
        }
        st.cfg.bar.hidden_apps.push("app10".into());
        st.screen.add(today.add(-7), "app12", 600);
        st.screen.add(today.add(-6), "app11", 50);
        st.start_frequent = frequent(&st);
        let (top, lower) = groups(&st);
        assert_eq!(top.len(), 6);
        assert_eq!(lower, ["app11", "app9", "app6", "app7"]);
        st.cfg.search.recent = false;
        assert!(frequent(&st).is_empty());
    }
    #[test]
    fn classic_changes_only_the_list_and_keeps_the_search_location() {
        let mut st = fixture();
        let ctx = Ctx { monitor: 0, apps: 12, w: 1920., h: 1080. };
        let key = crate::views::key(&st, &What::Start,ctx.monitor);
        let before = size(ctx);
        for next in [StartList::Programs, StartList::Recent] {
            st.start_list = next;
            assert_eq!(crate::views::change(&key, &crate::views::key(&st, &What::Start,ctx.monitor)), crate::views::Change::Content);
            assert_eq!(size(ctx), before);
        }
        st.start_list = StartList::Programs;
        assert_eq!(count(&st), 16. * ROW);
        st.start_list = StartList::Recent;
        assert_eq!(count(&st), 0.);
        st.drafts.insert(Field::Search, smooth_core::edit::TextBox::new("test"));
        assert_eq!(crate::views::change(&key, &crate::views::key(&st, &What::Start,ctx.monitor)), crate::views::Change::Page);
        assert_eq!(super::super::start::size(&st, ctx), before);
    }
}

pub fn size(ctx: Ctx) -> (f32, f32) {
    ((ctx.w - 28.).clamp(300., 568.), (ctx.h - 100.).clamp(320., 624.))
}

fn separator(ui: &Ui, a: Rect) {
    ui.p.fill(rect(a.x, a.cy().floor(), a.w, 1.), 0., ui.c.line);
}

fn search_box(ui: &mut Ui, r: Rect) {
    ui.field(r, Field::Search, label("Search programs and files", "プログラムとファイルの検索"), Some(g::SEARCH), 14.);
}

fn account(ui: &mut Ui, mut a: Rect) {
    let (st, c) = (ui.st, ui.c);
    let name = if st.user.is_empty() { &st.cfg.general.name } else { &st.user };
    let face = a.cut_top((a.h - 30.).min(69.));
    let sz = (face.h - 6.).min(58.);
    let frame = face.center(sz, sz);
    let radius = sz / 2.;
    if let Some(b) = st.icon(crate::icons::CLASSIC_FACE) {
        ui.p.image(&b, frame, radius, 1.);
    } else {
        ui.p.fill(frame, radius, c.accent);
        let initial: String = name.chars().next().unwrap_or('S').to_uppercase().collect();
        ui.center(&initial, frame, sz * 0.43, 600, c.on_accent);
    }
    ui.p.stroke(frame.inset(-1., -1.), radius + 1., 1., c.rim.0);
    ui.spot(frame, tr("Account settings"), radius, Act::Url("ms-settings:yourinfo".into())).tip = Some(tr("Account settings").into());
    ui.center(name, a.inset(6., 0.), 14., 600, c.text);
    let link = ui.spot(a, name, 12., Act::Url("shell:Profile".into()));
    link.alt = Act::Url("ms-settings:yourinfo".into());
    link.tip = Some(name.clone());
}

fn providers(st: &State) -> [(bool,&'static str,&'static str);3] {
    let s = &st.cfg.search;
    [(s.start_chatgpt,"ChatGPT","https://chatgpt.com/"),
     (s.start_claude,"Claude","https://claude.ai/new"),
     (s.start_gemini,"Gemini","https://gemini.google.com/app")]
}
fn assistants(ui: &mut Ui, mut a: Rect, count: usize) {
    let st = ui.st;
    let w = ((a.w-8.)/count as f32).min(52.);
    a = a.center(w*count as f32,a.h);
    for (i,(on,name,url)) in providers(st).into_iter().enumerate() {
        if !on { continue; }
        let button = a.cut_left(w).inset(2.5,3.);
        let local = st.apps.iter().find(|a| a.name.eq_ignore_ascii_case(name) && !a.id.is_empty());
        let act = local.map_or_else(||Act::Url(url.into()),|a|Act::Launch(a.id.clone()));
        let color = [ui.c.text, smooth_core::color::rgb(0xe38a62),smooth_core::color::rgb(0x81a3ff)][i];
        ui.p.fill(button,11.,color.alpha(if i==0 {0.07} else {0.12}));
        let size = 21.0_f32.min(button.h - 3.).min(button.w - 3.);
        start_lift::assistant(ui,button.center(size,size),i,local.map(|a|a.id.as_str()));
        let spot = ui.spot(button,name,11.,act);
        spot.tip = Some(if local.is_some(){format!("{name}　右クリックで Web 版")}else{format!("{name}　Web 版")});
        spot.alt = Act::Url(url.into());
    }
}
fn commands(ui: &mut Ui, mut a: Rect) {
    let (st, c) = (ui.st, ui.c);
    let entries = [
        (g::FILE, label("Documents", "ドキュメント"), "shell:Personal", false),
        (g::PICTURE, label("Pictures", "ピクチャ"), "shell:My Pictures", false),
        ('\u{E90B}', label("Music", "ミュージック"), "shell:My Music", false),
        (g::CLOCK, label("Recent Items", "最近使った項目"), "recent", true),
        (g::SCREEN, label("Computer", "コンピューター"), "shell:MyComputerFolder", !st.cfg.search.recent),
        (g::NETWORK, label("Network", "ネットワーク"), "shell:NetworkPlacesFolder", false),
        (g::DOWNLOAD, label("Downloads", "ダウンロード"), "shell:Downloads", false),
        ('\u{E9E9}', label("Control Panel", "コントロール パネル"), "shell:ControlPanelFolder", true),
        ('\u{E749}', label("Devices and Printers", "デバイスとプリンター"), "ms-settings:printers", false),
        (g::APPS, label("Default Programs", "既定のプログラム"), "ms-settings:defaultapps", false),
        (g::SETTINGS, label("Smooth settings", "Smooth の設定"), "smooth", false),
        (g::WINDOW, label("Run…", "ファイル名を指定して実行"), "run", false),
    ];
    let foot = a.cut_bottom(FOOT);
    let count = providers(st).iter().filter(|(on,_,_)|*on).count();
    let account_height = if count==0 {(a.h * 0.19).clamp(61., 104.)} else {(a.h*0.16).clamp(52.,86.)};
    account(ui, a.cut_top(account_height));
    if count > 0 {
        let h = (a.h*0.10).clamp(29.,41.);
        assistants(ui,a.cut_top(h),count);
    }
    let n = entries.len() - usize::from(!st.cfg.search.recent);
    let height = (a.h - 2. * GAP) / n as f32;
    for (glyph, text, target, line) in entries {
        if target == "recent" && !st.cfg.search.recent {
            continue;
        }
        if line {
            separator(ui, a.cut_top(GAP).inset(10., 0.));
        }
        let r = a.cut_top(height).inset(0., 0.75);
        let selected = target == "recent" && st.start_list == StartList::Recent;
        let mut inner = r.inset(10., 0.);
        let act = match target {
            "recent" => {
                if selected {
                    ui.p.fill(r, 12., c.track);
                }
                ui.p.icon(g::RIGHT, inner.cut_right(13.), 10., c.dim);
                Act::StartList(if selected { StartList::Home } else { StartList::Recent })
            }
            "smooth" => Act::Open(What::Settings(Page::Search)),
            "run" => Act::RunDialog,
            _ => Act::Url(target.into()),
        };
        if r.w >= 166. {
            let bounds = inner.cut_left(20.).center(20., 20.);
            start_lift::glyph(ui, bounds, glyph, if selected { c.accent } else { c.dim });
            inner.cut_left(10.);
        }
        let size = if r.w < 166. || r.h < 24. || (target == "run" && inner.w < 148.) { 12. } else { 13.5 };
        ui.text(text, inner, size, if selected { 600 } else { 400 }, c.text);
        let button = ui.spot(r, text, 12., act);
        if target == "run" {
            button.tip = Some(label("Win + R  ·  Right click for Windows Run", "Win + R　右クリックで Windows 標準版").into());
            button.alt = Act::NativeRun;
        }
        if target == "recent" {
            button.alt = Act::Url("shell:Recent".into());
        }
        if target == "smooth" {
            button.alt = Act::Url("ms-settings:".into());
        }
    }
    // Use Smooth's session picker. Neither half performs an immediate power action.
    let mut action = foot.inset(1., 6.);
    let button = action;
    ui.p.fill(button, 14., c.track);
    action = action.inset(8., 0.);
    if action.w > 138. {
        start_lift::glyph(ui, action.cut_left(32.).center(20., 20.), g::POWER, c.text);
        ui.p.icon(g::RIGHT, action.cut_right(25.), 11., c.dim);
    }
    ui.center(tr("Shut down"), action, 13., 600, c.text);
    ui.spot(button, tr("Power"), 14., Act::Open(What::Menu(Menu::Power))).tip = Some(tr("Power").into());
}
/// Snapshot the ranking when Start opens, never while a pointer is over the list.
pub fn frequent(st: &State) -> Vec<String> {
    if !st.cfg.search.classic_start || !st.cfg.search.recent || !st.cfg.search.all_apps {
        return vec![];
    }
    let pins = pinned(st);
    let mut rest = Vec::new();
    {
        let mut totals = std::collections::BTreeMap::<&str, i64>::new();
        for delta in 0..7 {
            if let Some(day) = st.screen.days.get(&st.today().add(-delta).key()) {
                for (id, t) in day {
                    *totals.entry(id).or_default() += t;
                }
            }
        }
        let mut top: Vec<_> = totals.into_iter().collect();
        top.sort_by_key(|(_, time)| std::cmp::Reverse(*time));
        for (id, _) in top {
            if rest.len() == 6 {
                break;
            }
            if !pins.iter().any(|i| i == id) && st.app(id).is_some() && !st.cfg.bar.hidden_apps.iter().any(|i| i == id) {
                rest.push(id.to_owned());
            }
        }
    }
    rest
}

fn pinned(st: &State) -> Vec<String> {
    use smooth_core::start::Pin;
    if !st.cfg.search.pinned { return Vec::new(); }
    st.start_pins().0.into_iter().flat_map(|p| match p {
        Pin::App(id) => vec![id],
        Pin::Folder(folder) => folder.apps,
    }).filter(|id| !st.cfg.bar.hidden_apps.contains(id)).collect()
}

fn groups(st: &State) -> (Vec<String>, Vec<String>) {
    let mut pins = pinned(st);
    let mut rest: Vec<String> = st.start_frequent.iter().filter(|id| !pins.contains(id) && st.app(id).is_some()).cloned().collect();
    rest.extend(pins.split_off(pins.len().min(6)));
    (pins, rest)
}

fn count(st: &State) -> f32 {
    match st.start_list {
        StartList::Home => {
            let (p, q) = groups(st);
            (p.len() + q.len()) as f32 * ROW + if p.is_empty() || q.is_empty() { 0. } else { GAP }
        }
        StartList::Programs => st.apps.len() as f32 * ROW,
        StartList::Recent => st.recent.len() as f32 * ROW,
    }
}

pub fn draw(ui: &mut Ui) {
    let (st, c) = (ui.st, ui.c);
    // The host already supplies Smooth's tinted backdrop, corner mask, blur and rim.
    let mut panel = ui.p.area().inset(PAD, PAD);
    if !st.draft(Field::Search).trim().is_empty() {
        let bottom = panel.cut_bottom(FOOT);
        search_box(ui, bottom.inset(0., 6.));
        super::start::results(ui, panel.inset(5., 5.));
        return;
    }
    let right = panel.cut_right((panel.w * 0.39).clamp(134., 214.));
    let bottom = panel.cut_bottom(FOOT);
    search_box(ui, bottom.inset(0., 6.));
    let mut left = panel;
    left.cut_bottom(3.);
    ui.card(left);
    if st.start_list != StartList::Home || st.cfg.search.all_apps {
        let mut nav = left.cut_bottom(NAV).inset(5., 0.);
        separator(ui, nav.cut_top(1.).inset(8., 0.));
        let home = st.start_list == StartList::Home;
        let text = if home { label("All Programs", "すべてのプログラム") } else { tr("Back") };
        let dest = if home { StartList::Programs } else { StartList::Home };
        let s = ui.spot(nav, text, 12., Act::StartList(dest));
        if !home {
            s.tip = Some("Esc".to_owned());
        }
        ui.p.icon(if home { g::RIGHT } else { g::LEFT }, nav.cut_left(42.), 11., c.accent);
        nav.cut_left(9.);
        ui.text(text, nav, 13., 600, c.text);
    }
    if st.start_list != StartList::Home {
        let mut heading = left.cut_top(36.).inset(14., 0.);
        let title = if st.start_list == StartList::Recent { label("Recent Items", "最近使った項目") } else { label("All Programs", "すべてのプログラム") };
        separator(ui, heading.cut_bottom(1.));
        ui.text(title, heading, 13., 600, c.dim);
    }
    left = left.inset(5., 6.);
    ui.out.body = Some((left, count(st).max(left.h)));
    commands(ui, rect(right.x + 10., right.y, right.w - 10., right.h));
}

// Transparent monochrome logos need contrast when switching between glass themes.
// Only sample visible icons, with a fixed upper bound independent of source size.
pub(crate) fn needs_backplate(bgra: &[u8], dark: bool) -> bool {
    let (mut visible, mut low) = (0, 0);
    for px in bgra.chunks_exact(4).step_by((bgra.len() / 4 / 400).max(1)) {
        if px[3] < 80 {
            continue;
        }
        visible += 1;
        let v = (u32::from(px[0]) + u32::from(px[1]) * 6 + u32::from(px[2]) * 3) * 100;
        let a = u32::from(px[3]) * 10;
        if (dark && v < 18 * a) || (!dark && v > 85 * a) {
            low += 1;
        }
    }
    visible > 0 && low * 10 >= visible * 9
}
fn app_row(ui: &mut Ui, r: Rect, id: &str, name: &str) {
    let mut row = r.inset(1., 1.);
    let menu = Act::Open(What::Menu(Menu::StartApp(id.into())));
    let arrow = (ui.st.start_list == StartList::Home).then(|| row.cut_right(28.));
    let spot = ui.spot(row, name, 11., Act::Launch(id.into()));
    spot.alt = menu.clone();
    spot.tip = Some(name.to_owned());
    if let Some(arrow) = arrow {
        let more = label("App options", "アプリの操作");
        let s = ui.spot(arrow, &format!("{name} · {more}"), 11., menu.clone());
        s.alt = menu;
        s.tip = Some(more.into());
    }
    row.cut_left(5.);
    let key = ui.st.cfg.bar.icons.get(id).map_or(id, |s| s.as_str());
    let icon = row.cut_left(36.).center(30., 30.);
    start_lift::picture(ui, icon, key, name, if arrow.is_some() { 2 } else { 1 });
    if ui.p.sees(row) {
        row.cut_left(9.);
        ui.text(name, row, 14., 400, ui.c.text);
        if let Some(arrow) = arrow {
            ui.p.icon(g::RIGHT, arrow, 10., ui.c.faint);
        }
    }
}

pub fn body(ui: &mut Ui) {
    let st = ui.st;

    let mut a = ui.p.area();
    match st.start_list {
        StartList::Home => {
            let (pins, rest) = groups(st);
            if pins.is_empty() && rest.is_empty() {
                ui.empty(a, g::PIN, tr("Pinned"), tr("Right-click an app to pin it here"));
            }
            for id in &pins {
                app_row(ui, a.cut_top(ROW), id, &st.app_name(id));
            }
            if !pins.is_empty() && !rest.is_empty() {
                separator(ui, a.cut_top(GAP).inset(8., 0.));
            }
            for id in &rest {
                app_row(ui, a.cut_top(ROW), id, &st.app_name(id));
            }
        }
        StartList::Programs => {
            if st.apps.is_empty() {
                ui.empty(a, g::APPS, tr("All apps"), "");
            }
            for app in &st.apps {
                app_row(ui, a.cut_top(ROW), &app.id, &app.name);
            }
        }
        StartList::Recent => {
            if st.recent.is_empty() {
                ui.empty(a, g::CLOCK, label("No recent items", "最近使った項目はありません"), "");
            }
            for (name, path) in &st.recent {
                let mut row = a.cut_top(ROW).inset(2., 1.);
                let s = ui.spot(row, name, 11., Act::Url(path.clone()));
                s.alt = Act::Open(What::Menu(Menu::File(path.clone())));
                s.tip = Some(name.clone());
                row.cut_left(6.);
                start_lift::picture(ui, row.cut_left(34.).center(27., 27.), path, name, 1);
                row.cut_left(9.);
                ui.text(name, row, 13.5, 400, ui.c.text);
            }
        }
    }
}
