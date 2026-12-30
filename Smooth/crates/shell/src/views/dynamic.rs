//! The centre pill opens in place. It shares the bar's compositor, hit testing,
//! playback session and one-shot hover timer; there is no animation loop here.
use super::{bar, classic::label, home};
use crate::state::*;
use crate::ui::*;
use smooth_compose::painter::Shared;
use smooth_core::color::Color;
use smooth_core::config::{Edge, Island};
use smooth_core::date::{countdown, minutes};
use smooth_core::i18n::{long_date, tr};
use smooth_core::{rect, Rect};
use smooth_platform::media::Cmd;

fn dimensions(pill: &Pill) -> Option<(f32, f32)> {
    Some(match pill {
        Pill::Media => (344.0, 136.0),
        Pill::Timer => (316.0, 104.0),
        Pill::Idle | Pill::Next(..) => (318.0, 108.0),
        Pill::Toast => (404.0, 110.0),
        // Don't interfere with drag targets, codes, volume or a task needing attention.
        _ => return None,
    })
}

pub fn can_peek(st: &State, monitor:isize) -> bool {
    st.cfg.home.dynamic_island && dimensions(&st.pill(monitor)).is_some()
}

pub fn size(st: &State, sh: &Shared, ctx: Ctx) -> (f32, f32) {
    let compact = bar::size(st, sh, ctx, Island::Pill);
    match dimensions(&st.pill(ctx.monitor)) {
        Some((w, h)) if st.cfg.home.dynamic_island => (w.max(compact.0).min(ctx.w - 16.0).max(1.0), h),
        _ => compact,
    }
}

/// Only borrow empty space on the non-app side. A crowded bar grows vertically:
/// unlike a full panel, a hover must not evict a widget or shift a drag target.
pub fn expand(row: &mut [(Island, Rect)], width: f32, edge: Edge, size: (f32, f32)) {
    let Some(at) = row.iter().position(|p| p.0 == Island::Pill) else { return };
    let (before, rest) = row.split_at_mut(at);
    let (pill, after) = rest.split_first_mut().unwrap();
    let r = &mut pill.1;
    let wanted = (size.0 - r.w).max(0.0);
    if before.iter().any(|p| p.0 == Island::Apps) {
        let spare = width - crate::layout::MARGIN - after.last().map_or(r.right(), |p| p.1.right());
        let dx = wanted.min(spare.max(0.0));
        r.w += dx;
        for (_, b) in after {
            b.x += dx;
        }
    } else {
        let spare = before.first().map_or(r.x, |p| p.1.x) - crate::layout::MARGIN;
        let dx = wanted.min(spare.max(0.0));
        r.x -= dx;
        r.w += dx;
        for (_, b) in before {
            b.x -= dx;
        }
    }
    if edge == Edge::Bottom {
        r.y += r.h - size.1;
    }
    r.h = size.1;
}

pub(super) fn wash(ui: &Ui, tint: Color) {
    let a = ui.p.area();
    ui.p.fill_gradient(a, (a.h / 2.0).min(26.0), &[(0.0, tint.alpha(0.17)), (0.80, tint.alpha(0.025)), (1.0, tint.alpha(0.07))], true);
}

fn bar_line(ui: &Ui, line: Rect, ratio: f32, tint: Color) {
    let rail = rect(line.x, line.cy() - 2.0, line.w, 4.0);
    ui.p.fill(rail, 2.0, ui.c.track);
    if ratio > 0.0 {
        ui.p.fill(rect(rail.x, rail.y, (rail.w * ratio.min(1.0)).max(4.0), rail.h), 2.0, tint);
    }
}

// Use the updater's real byte progress and verification state, not network activity.
fn progress(stage: &Stage) -> (&'static str, f32) {
    match stage {
        Stage::Ready => (tr("Starting it"), 1.0),
        Stage::Fetching(v) if *v > 0.95 => (label("Verifying file…", "整合性を確認中…"), v.clamp(0.0, 1.0)),
        Stage::Fetching(v) => (label("Downloading update", "更新をダウンロード中"), v.clamp(0.0, 1.0)),
        _ => ("", 0.0),
    }
}

pub(super) fn download_label(st: &State) -> String {
    let (text, v) = progress(&st.update.stage);
    format!("Smooth LIZE · {text} {}", bar::percent(v))
}

pub(super) fn download(ui: &mut Ui, r: Rect) {
    let (text, v) = progress(&ui.st.update.stage);
    let c = ui.c;
    wash(ui, c.accent);
    let mut a = r.inset(12.0, 0.0);
    let badge = a.cut_left(30.0).center(30.0, 30.0);
    ui.p.fill(badge, 15.0, c.accent.alpha(0.18));
    ui.p.icon(if v >= 1.0 { g::CHECK } else { g::DOWNLOAD }, badge, 15.0, c.accent);
    a.cut_left(10.0);
    ui.right(&bar::percent(v), a.cut_right(46.0), 13.0, 600, c.text);
    a.cut_right(6.0);
    ui.text(text, rect(a.x, 7.0, a.w, 19.0), 12.5, 600, c.text);
    bar_line(ui, rect(a.x, 28.0, a.w, 8.0), v, c.accent);
}

// The row under the cursor stays a Home target. New controls appear towards
// the desktop, so a click after a short pause cannot accidentally skip a song.
fn controls(row: &mut Rect, edge: Edge) -> Rect {
    if edge == Edge::Bottom {
        row.cut_top(32.0)
    } else {
        row.cut_bottom(32.0)
    }
}

pub fn draw(ui: &mut Ui) {
    let (st, c) = (ui.st, ui.c);
    let pill = st.pill(ui.ctx.monitor);
    if !st.cfg.home.dynamic_island || dimensions(&pill).is_none() {
        return bar::draw(ui, Island::Pill);
    }
    let area = ui.p.area();
    if let Some((name, action)) = bar::whole(st, Island::Pill,ui.ctx.monitor) {
        let s = ui.spot(area, &name, 26.0, action);
        s.alt = Act::Open(What::Menu(Menu::Bar));
        s.glow = None;
    }
    let tint = if pill == Pill::Media { bar::music_color(st) } else { c.accent };
    wash(ui, tint);
    let mut r = area.inset(16.0, 12.0);
    match pill {
        Pill::Media => {
            let Some(t) = &st.track else { return };
            let keys = controls(&mut r, st.cfg.bar.edge);
            // Leave finite-duration players a timeline; live sources get no fake length.
            if t.duration.is_finite() && t.duration > 0.0 {
                let now = t.now().clamp(0.0, t.duration);
                let v = (now / t.duration) as f32;
                let line = if st.cfg.bar.edge == Edge::Bottom { r.cut_top(24.0) } else { r.cut_bottom(24.0) };
                bar_line(ui, line, v, tint);
                if keys.w >= 254.0 {
                    ui.text(&countdown(now as i64), rect(keys.x, keys.y, 60.0, keys.h), 11.5, 500, c.dim);
                    ui.right(&countdown(t.duration as i64), rect(keys.right() - 60.0, keys.y, 60.0, keys.h), 11.5, 500, c.dim);
                }
                if t.can_seek {
                    ui.p.circle(line.x + line.w * v, line.cy(), 4.5, tint.mix(c.text, 0.25));
                    let s = ui.spot(line, tr("Position"), 0.0, Act::Slide(Slide::Seek));
                    s.role = Role::Slider;
                    s.glow = None;
                    s.value = v;
                }
            }
            home::transport_keys(ui, keys, t.playing, t.can_prev.then_some(Cmd::Prev), Some(Cmd::Toggle), t.can_next.then_some(Cmd::Next));
            let tile = if r.w >= 190.0 { 50.0 } else { 34.0 };
            let cover = r.cut_left(tile).center(tile, tile);
            if let Some((_, b, _)) = &st.cover {
                ui.p.image(b, cover, 14.0, 1.0);
            } else {
                ui.p.fill(cover, 14.0, c.card);
                ui.picture(&IconRef::App(t.app.clone()), cover.center(32.0, 32.0));
            }
            r.cut_left(12.0);
            if r.w >= 118.0 {
                let meter = r.cut_right(30.0);
                if t.playing && st.look.animations {
                    ui.out.wave = Some((meter.center(26.0, 20.0), tint));
                } else {
                    ui.p.icon(if t.playing { g::HEADPHONES } else { g::PAUSE }, meter, 15.0, c.dim);
                }
                r.cut_right(10.0);
            }
            let mut title = r.center(r.w, 42.0);
            ui.text(&t.title, title.cut_top(23.0), 15.0, 600, c.text);
            ui.text(if t.artist.is_empty() { tr("Unknown artist") } else { &t.artist }, title, 12.5, 400, c.dim);
        }
        Pill::Timer => {
            let Some(t) = &st.timer else { return };
            let left = t.left().as_secs_f32();
            let mut keys = controls(&mut r, st.cfg.bar.edge);
            let (icon, action) = if t.paused.is_some() { (g::PLAY, tr("Resume")) } else { (g::PAUSE, tr("Pause")) };
            let compact = keys.w < 192.0;
            ui.button(keys.cut_left(keys.w / 2.0 - 4.0), Some(icon), if compact { "" } else { action }, Kind::Normal, Act::TimerPause).label = action.into();
            keys.cut_left(8.0);
            ui.button(keys, Some(g::CLOSE), if compact { "" } else { tr("End") }, Kind::Normal, Act::TimerStop).label = tr("End").into();
            let ring = r.cut_left(36.0);
            ui.p.ring(ring.cx(), ring.cy(), 14.0, 3.0, (left / t.total.max(1) as f32).clamp(0.0, 1.0), tint, c.track);
            ui.p.icon(if t.focus { g::FOCUS } else { g::TIMER }, ring, 12.0, c.text);
            r.cut_left(10.0);
            ui.text(&countdown(left.ceil() as i64), r.cut_left(104.0_f32.min(r.w)), if compact { 16.0 } else { 21.0 }, 600, c.text);
            if r.w > 54.0 {
                ui.right(
                    if t.paused.is_some() {
                        tr("Paused")
                    } else if t.focus {
                        tr("Focus")
                    } else {
                        tr("Timer")
                    },
                    r,
                    13.0,
                    500,
                    c.dim,
                );
            }
        }
        Pill::Toast => {
            let Some(n) = st.toast.as_ref().map(|t| &t.note) else { return };
            let mut header = r.cut_top(34.0);
            let icon = header.cut_left(34.0);
            if !n.aumid.is_empty() || n.face.is_some() {
                ui.sender(n, icon);
            } else {
                ui.p.icon(g::BELL, icon, 18.0, c.accent);
            }
            header.cut_left(10.0);
            ui.icon_button(header.cut_right(30.0).center(28.0, 28.0), g::CLOSE, tr("Dismiss"), Act::NoteDismiss(n.id));
            ui.text(if n.title.is_empty() { &n.app } else { &n.title }, header, 14.0, 600, c.text);
            r.cut_top(6.0);
            ui.para(if n.body.is_empty() { &n.app } else { &n.body }, r, 12.5, c.dim);
        }
        Pill::Idle | Pill::Next(..) => {
            let mut keys = controls(&mut r, st.cfg.bar.edge);
            for min in [5, 15] {
                if keys.w < 148.0 {
                    break;
                }
                let key = keys.cut_left(72.0);
                let name = format!("{min} {}", tr("min"));
                ui.button(key, Some(g::TIMER), &name, Kind::Normal, Act::Timer(min * 60)).label = format!("{} {name}", tr("Timer"));
                keys.cut_left(6.0);
            }
            let focus = format!("{} {} {}", tr("Focus"), st.cfg.home.focus_minutes, tr("min"));
            ui.button(keys, Some(g::FOCUS), if keys.w >= 116.0 { &focus } else { "" }, Kind::Primary, Act::Focus).label = focus.clone();
            let (title, sub) = match pill {
                Pill::Next(start, title) => (title, st.clock(minutes(start))),
                _ => (bar::greeting(st), long_date(st.today())),
            };
            if r.w >= 214.0 {
                let clock = r.cut_right(88.0);
                ui.right(&st.clock(minutes(st.now)), clock, 17.0, 600, c.text);
            }
            let mut title_box = r.center(r.w, 40.0);
            ui.text(&title, title_box.cut_top(21.0), 13.5, 600, c.text);
            ui.text(&sub, title_box, 12.0, 400, c.dim);
        }
        _ => {}
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::views::{change, key, topic, topics, Change};
    use std::time::{Duration, Instant};

    fn state() -> State {
        let look = smooth_platform::util::SystemLook { dark: true, transparency: true, animations: true, h24: true, language: "en", accent: None };
        State::new(Default::default(), look)
    }

    #[test]
    fn update_paints_in_place_and_yields_to_time_sensitive_actions() {
        let mut st = state();
        let compact = What::Island(Island::Pill);
        assert_eq!(st.pill(0), Pill::Idle);
        assert!(can_peek(&st,0));
        assert_eq!(change(&key(&st, &compact,0), &key(&st, &What::DynamicIsland,0)), Change::Page);
        st.update.stage = Stage::Fetching(0.1);
        assert_eq!(st.pill(0), Pill::Download);
        assert!(!can_peek(&st,0));
        let fetching = key(&st, &compact,0);
        st.update.stage = Stage::Fetching(0.97);
        assert_eq!(change(&fetching, &key(&st, &compact,0)), Change::InPlace);
        assert_ne!(topics(&compact) & topic::UPDATE, 0);
        assert!(matches!(bar::whole(&st, Island::Pill,0), Some((_, Act::Open(What::Update)))));
        let until = Instant::now() + Duration::from_secs(10);
        st.code = Some(Code { digits: "123456".into(), from: "Demo".into(), copied: false, until });
        assert_eq!(st.pill(0), Pill::Code);
        st.shot = Some(Shot { id: 1, until, away: false });
        assert_eq!(st.pill(0), Pill::Shot);
        st.volume_until = Some(until);
        assert_eq!(st.pill(0), Pill::Volume);
        st.volume_until = None;
        st.shot = None;
        st.code = None;
        st.update.stage = Stage::Failed("offline".into());
        assert_eq!(st.pill(0), Pill::Idle);
    }

    #[test]
    fn disabled_retains_original_pill_and_peek_always_stays_attached() {
        let mut st = state();
        for floating in [false, true] {
            st.cfg.bar.floating_panels = floating;
            assert_eq!(crate::overlay::grows_from(&st, &What::DynamicIsland), Some(Island::Pill));
        }
        st.cfg.home.dynamic_island = false;
        assert!(!can_peek(&st,0));
        st.update.stage = Stage::Fetching(0.5);
        assert_eq!(st.pill(0), Pill::Idle);
    }

    #[test]
    fn buttons_never_replace_the_original_click_target_on_either_edge() {
        for pill in [Pill::Idle, Pill::Media, Pill::Timer] {
            let (w, h) = dimensions(&pill).unwrap();
            let area = rect(0.0, 0.0, w, h);
            let top = controls(&mut area.inset(16.0, 12.0), Edge::Top);
            let bottom = controls(&mut area.inset(16.0, 12.0), Edge::Bottom);
            assert!(top.y >= bar::PILL_H);
            assert!(bottom.bottom() <= h - bar::PILL_H);
        }
    }

    #[test]
    fn short_hover_reverses_without_jumping_and_reduced_motion_snaps() {
        use smooth_motion::{Animated, Motion};
        let start = Instant::now();
        let middle = start + Duration::from_millis(78);
        let end = start + Duration::from_secs(1);
        let mut h = Animated::new(bar::PILL_H);
        let full = dimensions(&Pill::Media).unwrap().1;
        let motion = Motion::default();
        h.go(start, full, motion.follow());
        let pose = h.value(middle);
        assert!(pose > bar::PILL_H && pose < full);
        h.go(middle, bar::PILL_H, motion.sink());
        assert!((pose - h.value(middle)).abs() < 0.001);
        assert!(h.settled(end));
        assert_eq!(h.value(end), bar::PILL_H);
        let reduced = Motion { reduced: true, ..motion };
        h.go(end, full, reduced.follow());
        assert!(h.settled(end));
        assert_eq!(h.value(end), full);
    }
}
