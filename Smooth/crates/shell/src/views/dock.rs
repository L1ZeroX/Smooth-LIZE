//! App folders on the bar are projections of real pins. Motion lives in the compositor.
use super::classic::label;
use crate::state::*;
use crate::ui::*;
use smooth_core::config::Edge;
use smooth_core::i18n::tr;
use smooth_core::{rect, Rect};

pub fn title(st: &State, id: &str) -> String {
    let ids = st.cfg.bar.dock_group(id).unwrap_or_default();
    let names = ids.iter().take(3).map(|i| st.app_name(i)).collect::<Vec<_>>().join(" · ");
    format!("{}  {names}", label("Folder", "フォルダー"))
}

fn capacity(width: f32) -> usize {
    (((width - 42.0) / 80.0) as usize).clamp(1, 5)
}

pub fn size(st: &State, ctx: Ctx, id: &str) -> (f32, f32) {
    let count = st.cfg.bar.dock_group(id).map_or(0, |v| v.len());
    let slots = count.min(capacity(ctx.w));
    let width = (24.0 + slots as f32 * 88.0).max(216.0).min((ctx.w - 24.0).max(1.0));
    (width, if count > slots { 180.0 } else { 148.0 })
}

// The hit rows stay still throughout the fan, including when a card is raised.
fn cell(width: f32, i: usize, n: usize) -> (Rect, Rect) {
    let w = ((width - 20.0) / n.max(1) as f32).min(100.);
    let u = i as f32 - (n as f32 - 1.) * 0.5;
    let x = width * 0.5 + u * w;
    let side = (w.min(54.) - 8.).max(1.);
    (rect(x - w * 0.5 + 1., 40., (w - 2.).max(1.), 96.), rect(x - side * 0.5, 49. + 4.0 * u * u, side, side))
}

pub fn draw(ui: &mut Ui, id: &str, page: usize) {
    let st = ui.st;
    let c = ui.c;
    let w = ui.p.area().w;
    let ids = st.cfg.bar.dock_group(id).unwrap_or_default();
    let count = ids.len();
    if count == 0 {
        ui.center(label("Folder no longer available", "フォルダーは解除されました"), ui.p.area(), 13., 500, c.dim);
        return;
    }
    let cap = capacity(ui.ctx.w);
    let pages = count.div_ceil(cap);
    let page = page.min(pages - 1);
    let shown = &ids[page * cap..((page + 1) * cap).min(count)];
    let n = shown.len();
    // Keep the same identity across pages, and give the icon nearest the pocket the lead.
    ui.p.icon(g::FOLDER, rect(17., 10., 21., 24.), 15., c.accent);
    ui.text(label("Folder", "フォルダー"), rect(45., 10., w - 122., 24.), 13., 600, c.text);
    let counter = rect(w - 76., 13., 30., 18.);
    ui.p.fill(counter, 9., c.text.alpha(0.07));
    ui.center(&format!("{count}"), counter, 11.5, 600, c.dim);
    ui.icon_button(rect(w - 44., 6., 34., 32.), g::MORE, tr("Menu"), Act::Open(What::Menu(Menu::DockFolder(id.to_string()))));
    for (i, key) in shown.iter().enumerate() {
        let (hit, r) = cell(w, i, n);
        let name = st.app_name(key);
        let icon = st.cfg.bar.icons.get(key).unwrap_or(key);
        let draw = st.icon(icon).map(|b| Drawn::Icon(b, 1.)).unwrap_or_else(|| Drawn::Letter(name.clone()));
        ui.out.sprites.push(Sprite { key: key.clone(), r, draw, badge:None, magnify: false });
        let s = ui.spot(hit, &name, 16., Act::App(key.clone()));
        s.alt = Act::Open(What::Menu(Menu::App(key.clone())));
        s.detail = label("Right-click for options", "右クリックで操作").into();
        ui.center(&name, rect(hit.x + 2., 112., hit.w - 4., 19.), 12., 500, c.text);
        if let Some(t) = st.tasks.iter().find(|t| &t.id == key && !t.windows.is_empty()) {
            let on = t.windows.contains(&st.active);
            let length = if on { 14. } else { 5. };
            let color = if st.alert(t) {
                c.warn
            } else if on {
                c.accent
            } else {
                c.faint
            };
            ui.p.fill(rect(hit.cx() - length * 0.5, 133., length, 3.), 1.5, color);
        }
    }
    if pages > 1 {
        let mid = w / 2.;
        ui.icon_button(rect(mid - 72., 142., 32., 31.), g::LEFT, tr("Previous"), Act::DockPage((page + pages - 1) % pages));
        ui.center(&format!("{} / {pages}", page + 1), rect(mid - 38., 142., 76., 31.), 12., 500, c.dim);
        ui.icon_button(rect(mid + 40., 142., 32., 31.), g::RIGHT, tr("Next"), Act::DockPage((page + 1) % pages));
    }
}

/// Offsets from the closed pocket to each card, in layout units.
pub fn pose(area: Rect, r: Rect, edge: Edge) -> (f32, f32, f32) {
    let u = (r.cx() - area.cx()) / 88.;
    (area.cx() - r.w / 2. + u * 3., if edge == Edge::Bottom { area.bottom() - r.h * 0.55 } else { -r.h * 0.45 }, u)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn fan_is_centered_clickable_and_paged() {
        for width in [280., 350., 480., 1920.] {
            for count in 2..33 {
                let cap = capacity(width);
                let w = (24. + count.min(cap) as f32 * 88.).max(216.).min(width - 24.);
                let mut visited = 0;
                for first in (0..count).step_by(cap) {
                    let n = (count - first).min(cap);
                    let mut right = 0.;
                    for i in 0..n {
                        let (hit, art) = cell(w, i, n);
                        assert!(hit.x >= right && hit.right() <= w && hit.contains(art.cx(), art.cy()));
                        assert!(art.bottom() < 112.);
                        assert!((art.cx() + cell(w, n - 1 - i, n).1.cx() - w).abs() < 0.01);
                        let a = rect(0., 0., w, 148.);
                        assert!(pose(a, art, Edge::Bottom).1 > art.y && pose(a, art, Edge::Top).1 < art.y);
                        right = hit.right();
                        visited += 1;
                    }
                }
                assert_eq!(visited, count);
            }
        }
    }
}
