//! Dock-style hover. Only Transform.Scale is animated, on the compositor. Text and
//! input rectangles never move; the scrolling list owns its own icon visuals.
use crate::{
    surface::{px, Cx},
    ui::{self, Ui},
};
use smooth_compose::{glass::scale, Bitmap, Layer, Painter};
use smooth_core::{
    color::{rgb, Color, Palette},
    Rect,
};
use std::{collections::BTreeMap, rc::Rc, time::Duration};
use windows::{core::Result, UI::Composition::ContainerVisual};
use windows_numerics::{Vector2, Vector3};

#[derive(Clone)]
enum Art {
    Bitmap(Rc<Bitmap>),
    Glyph(char, Color),
    Letter(String),
    Assistant(usize),
}
impl PartialEq for Art {
    fn eq(&self, o: &Self) -> bool {
        match (self, o) {
            (Self::Bitmap(a), Self::Bitmap(b)) => Rc::ptr_eq(a, b),
            (Self::Glyph(a, c), Self::Glyph(b, d)) => a == b && c == d,
            (Self::Letter(a), Self::Letter(b)) => a == b,
            (Self::Assistant(a), Self::Assistant(b)) => a == b,
            _ => false,
        }
    }
}
#[derive(Clone, PartialEq)]
pub struct Icon {
    row: usize,
    count: usize,
    r: Rect,
    art: Art,
}
impl Icon {
    fn hit(&self, i: usize) -> bool {
        (self.row..self.row + self.count).contains(&i)
    }
    fn growth(&self) -> f32 {
        if matches!(self.art, Art::Glyph(..)) {
            1.29
        } else if self.r.y < 8. {
            1.17
        } else {
            1.22
        }
    }
    // The pivot is below the centre, so enlargement also lifts the icon.
    fn pivot(&self) -> f32 {
        if self.r.y < 8. {
            9.
        } else {
            12.
        }
    }
    fn paint(&self, p: &Painter, c: &Palette, r: Rect) {
        match &self.art {
            Art::Glyph(g, col) => p.icon(*g, r, r.h * 0.8, *col),
            Art::Letter(name) => ui::letter(p, c, name, r),
            Art::Assistant(1) => {
                let (x,y) = (r.x+r.w*0.5,r.cy());
                let color = rgb(if c.dark {0xf49b76} else {0xbc5027});
                for i in 0..14 {
                    let (sx,sy) = ((i as f32+0.25)*std::f32::consts::TAU/14.).sin_cos();
                    let d = r.w * [0.46,0.38,0.47,0.42][i%4];
                    p.ray((x,y),(x+sx*d,y+sy*d), r.w*0.10,color);
                }
            }
            Art::Assistant(2) => p.sparkle(r,&[(0.,rgb(0xff756f)),(0.32,rgb(0xb098ff)),(0.62,rgb(0x478bff)),(1.,rgb(0x61dcdc))]),
            Art::Assistant(_) => ui::letter(p, c, "GPT", r),
            Art::Bitmap(b) => {
                let low = crate::views::classic::needs_backplate(&b.bgra, c.dark);
                if low {
                    p.fill(r, r.h * 0.3, if c.dark { rgb(0xe5e8ef) } else { rgb(0x2f3441) });
                }
                p.image_fit(b, if low { r.inset(r.w * 0.1, r.h * 0.1) } else { r }, 1.);
            }
        }
    }
    fn emit(self, ui: &mut Ui) {
        if ui.lift_band.is_some() {
            ui.out.lifts.push(self);
        } else {
            self.paint(ui.p, &ui.c, self.r);
        }
    }
}
pub fn glyph(ui: &mut Ui, r: Rect, g: char, c: Color) {
    // The following spot is the command this glyph belongs to.
    Icon { row: ui.out.spots.len(), count: 1, r, art: Art::Glyph(g, c) }.emit(ui)
}
pub fn assistant(ui: &mut Ui, r: Rect, provider: usize, local_id: Option<&str>) {
    let art = local_id.and_then(|id| ui.st.icon(id)).map(Art::Bitmap).unwrap_or(Art::Assistant(provider));
    Icon { row: ui.out.spots.len(), count: 1, r, art }.emit(ui)
}
pub fn picture(ui: &mut Ui, r: Rect, key: &str, name: &str, count: usize) {
    let wanted = match ui.lift_band {
        Some((top, bottom)) => r.bottom() > top && r.y < bottom,
        None => ui.p.sees(r),
    };
    if !wanted {
        return;
    }
    let art = ui.st.icon(key).map(Art::Bitmap).unwrap_or_else(|| Art::Letter(name.to_owned()));
    Icon { row: ui.out.spots.len() - count, count, r, art }.emit(ui)
}

struct Entry {
    icon: Icon,
    layer: Layer,
    rect: Rect,
    dark: bool,
}
#[derive(Default)]
pub struct Pool {
    items: BTreeMap<usize, Entry>,
    selected: Option<usize>,
    pressed: Option<usize>,
}
impl Pool {
    pub fn sync(&mut self, cx: &Cx, host: &ContainerVisual, icons: &[Icon]) -> Result<()> {
        if self.items.is_empty() && icons.is_empty() {
            return Ok(());
        }
        let kids = host.Children()?;
        let mut old = std::mem::take(&mut self.items);
        for icon in icons {
            let r = px(icon.r, cx.scale);
            let dark = cx.st.pal.dark;
            if let Some(entry) = old.remove(&icon.row) {
                if entry.icon == *icon && r == entry.rect && entry.dark == dark && !entry.layer.stale() {
                    self.items.insert(icon.row, entry);
                    continue;
                }
                kids.Remove(&entry.layer.visual)?;
            }
            let l = cx.gfx.layer()?;
            l.paint(icon.r.w, icon.r.h, cx.scale * 2., |p| icon.paint(p, &cx.st.pal, p.area()))?;
            l.stretch()?;
            l.visual.SetSize(Vector2 { X: r.w, Y: r.h })?;
            l.visual.SetOffset(Vector3 { X: r.x, Y: r.y, Z: 0. })?;
            l.visual.SetCenterPoint(Vector3 { X: r.w / 2., Y: r.h / 2. + icon.pivot() * cx.scale, Z: 0. })?;
            let value = amount(icon, self.selected, self.pressed);
            if value != 1. {
                scale(&l.visual, None, value, None, Duration::ZERO)?;
            }
            kids.InsertAtTop(&l.visual)?;
            self.items.insert(icon.row, Entry { icon: icon.clone(), rect: r, dark, layer: l });
        }
        for (_, e) in old {
            kids.Remove(&e.layer.visual)?;
        }
        Ok(())
    }
    pub fn select(&mut self, cx: &Cx, i: Option<usize>) -> Result<()> {
        self.set(cx, i, self.pressed.filter(|j| Some(*j) == i))
    }
    pub fn press(&mut self, cx: &Cx, i: usize, down: bool) -> Result<()> {
        self.set(cx, self.selected, down.then_some(i))
    }
    fn set(&mut self, cx: &Cx, next: Option<usize>, pressed: Option<usize>) -> Result<()> {
        if self.items.is_empty() {
            return Ok(());
        }
        let old = std::mem::replace(&mut self.selected, next);
        let down = std::mem::replace(&mut self.pressed, pressed);
        for item in self.items.values() {
            let was = amount(&item.icon, old, down);
            let to = amount(&item.icon, next, pressed);
            if was == to {
                continue;
            }
            let motion = if to < 1. {
                cx.motion.feedback()
            } else if to == 1. {
                cx.motion.sink()
            } else {
                cx.motion.follow()
            };
            scale(&item.layer.visual, None, to, motion, Duration::ZERO)?;
        }
        Ok(())
    }
}
fn amount(icon: &Icon, sel: Option<usize>, press: Option<usize>) -> f32 {
    if press.is_some_and(|i| icon.hit(i)) {
        0.94
    } else if sel.is_some_and(|i| icon.hit(i)) {
        icon.growth()
    } else {
        1.
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use smooth_core::rect;
    #[test]
    fn lift_and_return_without_moving_hit_areas() {
        for y in [5., 45., 85.] {
            let item = Icon { row: 4, count: 2, r: rect(8., y, 30., 30.), art: Art::Letter("A".into()) };
            let scale = amount(&item, Some(4), None);
            assert!(scale > 1.);
            assert_eq!(scale, amount(&item, Some(5), None));
            assert_eq!(1., amount(&item, Some(6), None));
            assert!(amount(&item, Some(4), Some(4)) < 1.);
            assert_eq!(1., amount(&item, None, None));
            let top = item.r.cy() - item.pivot() * (scale - 1.) - item.r.h * 0.5 * scale;
            assert!(top >= 0. && top < y);
        }
    }
}
