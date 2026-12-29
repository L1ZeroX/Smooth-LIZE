//! Settings. One TOML file; anything missing or wrong falls back to its default.
use crate::color::Color;
use crate::feeds::Town;
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::path::Path;

macro_rules! choice {
    ($(#[$m:meta])* $n:ident { $($v:ident),+ }) => {
        $(#[$m])*
        #[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
        #[serde(rename_all = "kebab-case")]
        pub enum $n { #[default] $($v),+ }
        impl $n { pub const ALL: &'static [$n] = &[$($n::$v),+]; }
    };
}

choice!(Edge { Bottom, Top });
choice!(
    /// Which open apps the bar of a screen shows, when there is one on every screen. `MainAndOwn`: all of them on the
    /// main one, elsewhere those with a window there. `Own`: on each those with a window there; pins stay on the main one.
    AppsOn { Everywhere, MainAndOwn, Own }
);
choice!(
    /// When the bar leaves by itself.
    Hide { Never, Covered, Always }
);
choice!(
    /// Which limit of an account stands for all of them.
    Number { Fullest, Session, Week }
);
choice!(
    /// What the numbers and rings of the AI limits stand for.
    Count { Left, Used }
);
choice!(
    /// How much of the AI limits the bar shows: only rings, one inside the other, or also words.
    Detail { Rings, Numbers, Names }
);
choice!(
    /// Which news of the agents in T3 Code the pill tells: none, only when one cannot go on alone, or also when one is done.
    Agents { Off, Needed, All }
);
choice!(
    /// Where an AI account is shown.
    Seat { Bar, Panel, Hidden }
);
choice!(
    /// What the disk island tells: the space that is left, or how busy the drive is.
    DiskShows { Free, Activity }
);
choice!(Glass { Live, Wallpaper, Solid });
choice!(Theme { Dark, Light, Auto });
choice!(MotionStyle { Springy, Calm });
choice!(MotionSpeed { Normal, Relaxed, Snappy });
choice!(Clock { Auto, H24, H12 });
choice!(Units { Celsius, Fahrenheit });
choice!(Size { Normal, Small, Large, Larger });
choice!(Engine { Google, DuckDuckGo, Bing, Brave });

impl Size {
    pub fn factor(self) -> f32 {
        match self {
            Size::Small => 0.88,
            Size::Normal => 1.0,
            Size::Large => 1.14,
            Size::Larger => 1.3,
        }
    }
}

impl Engine {
    pub fn url(self, q: &str) -> String {
        let base = match self {
            Engine::Google => "https://www.google.com/search?q=",
            Engine::DuckDuckGo => "https://duckduckgo.com/?q=",
            Engine::Bing => "https://www.bing.com/search?q=",
            Engine::Brave => "https://search.brave.com/search?q=",
        };
        format!("{base}{}", crate::search::encode(q))
    }
    pub fn name(self) -> &'static str {
        match self {
            Engine::Google => "Google",
            Engine::DuckDuckGo => "DuckDuckGo",
            Engine::Bing => "Bing",
            Engine::Brave => "Brave",
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "kebab-case")]
pub enum Island {
    Status,
    Pill,
    Apps,
    Memory,
    Cpu,
    Disk,
    Network,
    Ai,
    Github,
    ScreenTime,
    Wallpaper,
    Tray,
    ShowDesktop,
}

impl Island {
    pub const ALL: &'static [Island] = &[
        Island::Status,
        Island::Pill,
        Island::Apps,
        Island::Memory,
        Island::Cpu,
        Island::Disk,
        Island::Network,
        Island::Ai,
        Island::Github,
        Island::ScreenTime,
        Island::Wallpaper,
        Island::Tray,
        Island::ShowDesktop,
    ];
    /// The pill and the apps are the bar itself; the rest can be switched off.
    pub fn fixed(self) -> bool {
        matches!(self, Island::Pill | Island::Apps | Island::Status)
    }
}

#[derive(Clone, Debug, Default, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Config {
    pub general: General,
    pub look: Look,
    pub bar: Bar,
    pub home: Home,
    pub weather: WeatherCfg,
    pub search: SearchCfg,
    pub alerts: Alerts,
    pub games: Games,
    pub feeds: Feeds,
    pub ai: Ai,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct General {
    /// `auto`, or the code of one of the languages in `i18n`.
    pub language: String,
    pub name: String,
    pub size: Size,
    pub replace_taskbar: bool,
    pub win_key: bool,
    pub alt_tab: bool,
    pub media_keys: bool,
    /// Win+V opens our list of copied things.
    pub clips_key: bool,
    pub clock: Clock,
    pub week_starts_monday: bool,
    pub welcomed: bool,
    /// Ask GitHub for new versions.
    pub updates: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Look {
    pub theme: Theme,
    pub glass: Glass,
    /// 0.3 (clear) – 0.95 (nearly solid).
    pub tint: f32,
    /// `#rrggbb`; empty follows the wallpaper.
    pub accent: String,
    pub font: String,
    pub style: MotionStyle,
    pub speed: MotionSpeed,
    pub marquee: bool,
    pub album_colour: bool,
    /// Only an explicit opt-in enables the packaged desktop folder companion.
    pub desk_folders: bool,
    pub desk_fan: bool,
    pub desk_tiles: bool,
    pub desk_popup: bool,
    pub desk_motion: bool,
    pub desk_lift: bool,
    pub desk_menu: bool,
    pub desk_expand: bool,
    pub desk_size: Size,
    pub desk_sweep: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Bar {
    pub edge: Edge,
    pub order: Vec<Island>,
    pub all_screens: bool,
    /// Only with a bar on every screen.
    pub apps_on: AppsOn,
    pub input_language: bool,
    /// Open panels beside the bar without moving its islands.
    pub floating_panels: bool,
    pub hide: Hide,
    /// Physical pixels from the edge, counting the outermost row as one.
    pub reveal_px: i32,
    /// Per-executable edge distances. Never persist full paths or window titles.
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    pub app_reveal_px: BTreeMap<String, i32>,
    pub chat_guard: bool,
    pub chat_delay_ms: u64,
    /// Executable basenames whose bottom controls should remain clickable.
    pub edge_apps: Vec<String>,
    /// Only while the bar never hides.
    pub reserve_space: bool,
    /// App icon size in device-independent pixels.
    pub icon_size: f32,
    pub magnify: bool,
    pub middle_click_closes: bool,
    pub labels: bool,
    pub disk: DiskShows,
    /// App ids. `None` until the first change: then the taskbar's own pins are used.
    pub pins: Option<Vec<String>>,
    pub hidden_apps: Vec<String>,
    pub icons: BTreeMap<String, String>,
    pub start_pins: Option<Vec<String>>,
    /// Persistent notification icon identities, in the order they were pinned.
    pub tray_pins: Vec<String>,
}

impl Bar {
    pub fn toggle_tray_pin(&mut self, key: &str) {
        if self.tray_pins.iter().any(|k| k == key) {
            self.tray_pins.retain(|k| k != key);
        } else {
            self.tray_pins.push(key.to_owned());
            if !self.order.contains(&Island::Tray) {
                let at = self.order.iter().position(|i| *i == Island::Status).unwrap_or(0);
                self.order.insert(at, Island::Tray);
            }
        }
    }
}

impl Bar {
    pub const ICON_SIZE_MIN: f32 = 16.0;
    pub const REVEAL_MAX: i32 = 512;
    pub fn reveal_from_slider(v: f32) -> i32 {
        // Give the first 64 pixels more room without changing existing profile values.
        1 + (v.clamp(0., 1.).powi(2) * (Self::REVEAL_MAX - 1) as f32).round() as i32
    }
    pub fn reveal_position(&self) -> f32 {
        Self::position_for(self.reveal_px)
    }
    pub fn position_for(px: i32) -> f32 {
        ((px.clamp(1, Self::REVEAL_MAX) - 1) as f32 / (Self::REVEAL_MAX - 1) as f32).sqrt()
    }
    pub fn app_reveal(&self, path: &str) -> Option<i32> {
        if self.app_reveal_px.is_empty() { return None; }
        let name = Self::edge_name(path)?;
        self.app_reveal_px.iter().find(|(k,_)| k.eq_ignore_ascii_case(name)).map(|(_,v)| *v)
    }
    pub fn set_app_reveal(&mut self, path: &str, px: Option<i32>) {
        if let Some(exe) = Self::edge_name(path) {
            self.app_reveal_px.retain(|k,_| !k.eq_ignore_ascii_case(exe));
            if let Some(px) = px {
                self.app_reveal_px.insert(exe.to_owned(), px.clamp(1, Self::REVEAL_MAX));
            }
        }
    }
    pub fn nudge_app_reveal(&mut self, exe: &str, delta: i32) {
        if let Some(px) = self.app_reveal(exe) {
            self.set_app_reveal(exe, Some(px.saturating_add(delta)));
        }
    }
    pub fn max_reveal(&self) -> i32 {
        self.app_reveal_px.values().copied().fold(self.reveal_px, i32::max)
    }
    pub fn input_strip(&self) -> i32 {
        self.app_reveal_px.values().copied().fold(self.reveal_px.min(2), i32::min)
    }
    pub fn guarded(&self, exe: &str, chat: bool, editing: bool) -> bool {
        self.edge == Edge::Bottom && (self.protects(exe) || self.chat_guard && (chat || editing))
    }
    pub fn effective_reveal(&self, exe: &str, guarded: bool) -> i32 {
        self.app_reveal(exe).unwrap_or(if guarded { self.reveal_px.min(2) } else { self.reveal_px })
    }
    pub fn app_delay(&self, exe: &str, depth: i32, guarded: bool) -> Option<u64> {
        (1..=self.effective_reveal(exe, guarded)).contains(&depth)
            .then_some(if guarded { self.chat_delay_ms } else { 30 })
    }
    pub fn nudge_reveal(&mut self, pixels: i32) {
        self.reveal_px = self.reveal_px.saturating_add(pixels).clamp(1, Self::REVEAL_MAX);
    }
    pub fn edge_depth(&self, y: i32, height: i32) -> i32 {
        if self.edge == Edge::Bottom { height - y } else { y + 1 }
    }
    pub fn reveals(&self, depth: i32) -> bool {
        (1..=self.reveal_px).contains(&depth)
    }
    pub const PLAYERS: &'static [(&'static str,&'static str)] = &[
        ("Spotify.exe","Spotify"), ("AppleMusic.exe","Apple Music"), ("Music.UI.exe","メディア プレーヤー"),
        ("Microsoft.Media.Player.exe","Windows メディア プレーヤー"), ("wmplayer.exe","Windows Media Player Legacy"),
        ("vlc.exe","VLC"), ("mpv.exe","mpv"), ("foobar2000.exe","foobar2000"), ("MusicBee.exe","MusicBee"),
        ("iTunes.exe","iTunes"), ("AIMP.exe","AIMP"), ("PotPlayerMini64.exe","PotPlayer"),
    ];
    pub fn edge_name(path: &str) -> Option<&str> {
        let name = path.rsplit(['/', '\\']).next()?;
        (name.len() > 4 && name.get(name.len()-4..).is_some_and(|s|s.eq_ignore_ascii_case(".exe"))).then_some(name)
    }
    pub fn protects(&self, path: &str) -> bool {
        Self::edge_name(path).is_some_and(|name| self.edge_apps.iter().any(|s|s.eq_ignore_ascii_case(name)))
    }
    pub fn protect(&mut self, path: &str, enable: bool) {
        if let Some(name) = Self::edge_name(path) {
            self.edge_apps.retain(|s| !s.eq_ignore_ascii_case(name));
            if enable {self.edge_apps.push(name.to_owned());}
        }
    }
    pub fn control_delay(&self, depth: i32, chat: bool, editing: bool, player: bool) -> Option<u64> {
        if player && self.edge == Edge::Bottom {
            return (self.reveals(depth) && depth <= 2).then_some(self.chat_delay_ms);
        }
        self.reveal_delay(depth,chat,editing)
    }
    pub fn reveal_delay(&self, depth: i32, chat: bool, editing: bool) -> Option<u64> {
        if !self.reveals(depth) { return None; }
        if self.chat_guard && self.edge == Edge::Bottom && (chat || editing) {
            return (depth <= 2).then_some(self.chat_delay_ms);
        }
        Some(30)
    }
    pub const ICON_SIZE_MAX: f32 = 32.0;
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Home {
    pub media: bool,
    pub timer: bool,
    pub stash: bool,
    pub todo: bool,
    pub notifications: bool,
    pub calendar: bool,
    pub focus_minutes: i64,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct WeatherCfg {
    pub town: Option<Town>,
    pub units: Units,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct SearchCfg {
    /// Two-column Start. Existing profiles keep the original grid until enabled.
    pub classic_start: bool,
    pub start_chatgpt: bool,
    pub start_claude: bool,
    pub start_gemini: bool,
    pub run_history: bool,
    pub engine: Engine,
    pub files: bool,
    pub recent: bool,
    /// Every app below the pins in Start; without it the search still finds them.
    pub all_apps: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Alerts {
    pub do_not_disturb: bool,
    pub in_pill: bool,
    pub codes: bool,
    pub seconds: u32,
    pub agents: Agents,
    /// Screenshots wait in the pill for a moment, to be dragged somewhere.
    pub shots: bool,
    pub muted: Vec<String>,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Games {
    pub step_aside: bool,
    pub exes: Vec<String>,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Feeds {
    pub github: String,
    pub calendars: Vec<String>,
    pub clipboard: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Ai {
    /// Read what T3 Code knows.
    pub t3: bool,
    /// Read what the Claude app and Claude Code tell.
    pub claude: bool,
    pub codex: bool,
    /// Files and https addresses with numbers of one's own.
    pub sources: Vec<String>,
    pub number: Number,
    pub count: Count,
    pub detail: Detail,
    pub warn: bool,
    /// By account. For the others see `usage::seats`.
    pub accounts: BTreeMap<String, Seat>,
}

impl Default for General {
    fn default() -> Self {
        Self {
            language: crate::i18n::AUTO.into(),
            name: String::new(),
            size: Size::Normal,
            replace_taskbar: true,
            win_key: true,
            alt_tab: true,
            media_keys: true,
            clips_key: true,
            clock: Clock::Auto,
            week_starts_monday: true,
            welcomed: false,
            updates: true,
        }
    }
}
impl Default for Look {
    fn default() -> Self {
        Self {
            theme: Theme::Auto,
            glass: Glass::Live,
            tint: 0.62,
            accent: String::new(),
            font: String::new(),
            style: MotionStyle::Springy,
            speed: MotionSpeed::Normal,
            marquee: true,
            album_colour: true,
            desk_folders: false,
            desk_fan: true,
            desk_tiles: false,
            desk_popup: false,
            desk_motion: true,
            desk_lift: false,
            desk_menu: true,
            desk_expand: true,
            desk_size: Size::Normal,
            desk_sweep: true,
        }
    }
}
impl Default for Bar {
    fn default() -> Self {
        use Island::*;
        Self {
            edge: Edge::Bottom,
            order: vec![Disk, Memory, Cpu, Status, Pill, Apps, Ai],
            all_screens: true,
            apps_on: AppsOn::Everywhere,
            input_language: true,
            floating_panels: false,
            hide: Hide::Never,
            reveal_px: 6,
            app_reveal_px: BTreeMap::new(),
            chat_guard: true,
            chat_delay_ms: 350,
            edge_apps: Bar::PLAYERS.iter().map(|(exe,_)| String::from(*exe)).collect(),
            reserve_space: true,
            icon_size: 26.0,
            magnify: true,
            middle_click_closes: false,
            labels: true,
            disk: DiskShows::Free,
            pins: None,
            hidden_apps: vec![],
            icons: BTreeMap::new(),
            start_pins: None,
            tray_pins: vec![],
        }
    }
}
impl Default for Home {
    fn default() -> Self {
        Self { media: true, timer: true, stash: true, todo: true, notifications: true, calendar: true, focus_minutes: 25 }
    }
}
impl Default for WeatherCfg {
    fn default() -> Self {
        Self { town: None, units: Units::Celsius }
    }
}
impl Default for SearchCfg {
    fn default() -> Self {
        Self { classic_start: true, start_chatgpt: true, start_claude: false, start_gemini: false, run_history: true, engine: Engine::Google, files: true, recent: true, all_apps: true }
    }
}
impl Default for Alerts {
    fn default() -> Self {
        Self { do_not_disturb: false, in_pill: true, codes: true, seconds: 6, agents: Agents::Off, shots: true, muted: vec![] }
    }
}
impl Default for Games {
    fn default() -> Self {
        Self { step_aside: true, exes: vec![] }
    }
}
impl Default for Feeds {
    fn default() -> Self {
        Self { github: String::new(), calendars: vec![], clipboard: true }
    }
}

impl Default for Ai {
    fn default() -> Self {
        Self { t3: true, claude: true, codex: true, sources: vec![], number: Number::Fullest, count: Count::Left, detail: Detail::Rings, warn: true, accounts: BTreeMap::new() }
    }
}
impl Ai {
    /// What to show for a limit of which this share, 0–1, is used.
    pub fn shown(&self, used: f32) -> f32 {
        match self.count {
            Count::Left => 1.0 - used,
            Count::Used => used,
        }
    }
}
impl Config {
    /// One bad value must not throw away the whole file, so each section is read on its own.
    pub fn parse(text: &str) -> Config {
        let Ok(t) = text.parse::<toml::Table>() else { return Config::default() };
        fn section<T: for<'a> Deserialize<'a> + Default + Serialize>(t: &toml::Table, k: &str) -> T {
            let Some(v) = t.get(k) else { return T::default() };
            if let Ok(x) = v.clone().try_into() {
                return x;
            }
            // Drop the keys that do not parse, keep the rest.
            let mut good = toml::Table::new();
            for (key, val) in v.as_table().into_iter().flatten() {
                let mut one = toml::Table::new();
                one.insert(key.clone(), val.clone());
                if toml::Value::Table(one).try_into::<T>().is_ok() {
                    good.insert(key.clone(), val.clone());
                }
            }
            toml::Value::Table(good).try_into().unwrap_or_default()
        }
        let mut c = Config {
            general: section(&t, "general"),
            look: section(&t, "look"),
            bar: section(&t, "bar"),
            home: section(&t, "home"),
            weather: section(&t, "weather"),
            search: section(&t, "search"),
            alerts: section(&t, "alerts"),
            games: section(&t, "games"),
            feeds: section(&t, "feeds"),
            ai: section(&t, "ai"),
        };
        c.repair();
        c
    }
    /// Does anything need the notifications of other programs? If not, nobody reads them.
    pub fn reads_notifications(&self) -> bool {
        self.home.notifications || self.alerts.in_pill || self.alerts.codes
    }
    pub fn repair(&mut self) {
        // A language this version does not have, from a newer one or a typo, follows the system.
        if crate::i18n::find(&self.general.language).is_none() {
            self.general.language = crate::i18n::AUTO.into();
        }
        let mut seen = std::collections::HashSet::new();
        self.bar.order.retain(|i| seen.insert(*i));
        for (must, at) in [(Island::Pill, self.bar.order.len() / 2), (Island::Status, 0), (Island::Apps, usize::MAX)] {
            if !self.bar.order.contains(&must) {
                self.bar.order.insert(at.min(self.bar.order.len()), must);
            }
        }
        self.look.tint = if self.look.tint.is_finite() { self.look.tint.clamp(0.3, 0.95) } else { 0.62 };
        self.bar.reveal_px = self.bar.reveal_px.clamp(1, Bar::REVEAL_MAX);
        self.bar.chat_delay_ms = self.bar.chat_delay_ms.clamp(100, 1000);
        if !self.bar.app_reveal_px.is_empty() {
            let entries = std::mem::take(&mut self.bar.app_reveal_px);
            for (exe, px) in entries {
                self.bar.set_app_reveal(&exe, Some(px));
            }
        }
        self.bar.icon_size = if self.bar.icon_size.is_finite() { self.bar.icon_size.clamp(Bar::ICON_SIZE_MIN, Bar::ICON_SIZE_MAX).round() } else { 26.0 };
        if !matches!(self.look.accent.as_str(), "" | "windows") && Color::parse(&self.look.accent).is_none() {
            self.look.accent.clear();
        }
        self.alerts.seconds = self.alerts.seconds.clamp(2, 60);
        self.home.focus_minutes = self.home.focus_minutes.clamp(1, 240);
    }
    // Smooth LIZE. A new profile gets only the shared appearance and edge
    // behaviour. Previously saved profiles, even partial ones, take precedence.
    pub const LIZE_DEFAULTS: &'static str = r#"[general]
language = "ja"
win_key = true
replace_taskbar = true
clock = "h24"

[look]
theme = "dark"
glass = "live"
tint = 0.44368422
style = "calm"
speed = "normal"
desk_folders = false
desk_tiles = false
desk_popup = false
desk_lift = false
desk_motion = true
desk_menu = true
desk_expand = true

[bar]
edge = "bottom"
order = ["disk", "memory", "cpu", "pill", "apps", "ai", "status", "network", "show-desktop"]
all_screens = true
input_language = true
apps_on = "everywhere"
floating_panels = true
hide = "covered"
reveal_px = 129
chat_guard = true
chat_delay_ms = 450
reserve_space = true
icon_size = 28.0
magnify = true
labels = true
disk = "free"

[search]
classic_start = true
start_chatgpt = true
start_claude = false
start_gemini = false
"#;
    pub fn load(path: &Path) -> Config {
        let Some(t) = crate::store::read(path) else { return Config::parse(Self::LIZE_DEFAULTS) };
        if t.parse::<toml::Table>().is_err() {
            // A slip made by hand would otherwise be lost for good with the next change.
            let _ = std::fs::copy(path, path.with_extension("broken.toml"));
        }
        Config::parse(&t)
    }
    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        let text = toml::to_string_pretty(self).map_err(std::io::Error::other)?;
        crate::store::write_atomic(path, text.as_bytes())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn per_app_distance_follows_pointer_matches_exe_and_keeps_wait() {
        let mut bar = Config::parse("[bar]\nreveal_px=129\nchat_delay_ms=450").bar;
        assert_eq!(bar.app_delay("Discord.exe",3,true),None);
        bar.set_app_reveal(r"C:\Programs\Discord.exe",Some(16));
        bar.set_app_reveal("spotify.EXE",Some(1));
        bar.set_app_reveal("editor.exe",Some(300));
        for (name,chat,limit,delay) in [
            ("discord.EXE",true,16,450), ("Spotify.exe",false,1,450),
            ("editor.exe",false,300,30), ("other.exe",false,129,30),
        ] {
            let guarded=bar.guarded(name,chat,false);
            assert_eq!(bar.app_delay(name,0,guarded),None);
            assert_eq!(bar.app_delay(name,limit,guarded),Some(delay));
            assert_eq!(bar.app_delay(name,limit+1,guarded),None);
        }
        assert_eq!((bar.max_reveal(),bar.input_strip()),(300,1));
        assert_eq!(bar.app_delay("editor.exe",260,bar.guarded("editor.exe",false,true)),Some(450));
        bar.set_app_reveal("Discord.exe",None);
        assert_eq!(bar.effective_reveal("Discord.exe",true),2);
        bar.edge=Edge::Top;
        assert!(!bar.guarded("spotify.exe",true,true));
        assert_eq!(bar.app_delay("Spotify.exe",1,false),Some(30));
        assert_eq!(bar.app_delay("Spotify.exe",2,false),None);
    }
    #[test]
    fn per_app_profile_roundtrip_normalises_names_and_keeps_global() {
        let mut c=Config::parse("[bar]\nreveal_px=1\n[bar.app_reveal_px]\n'abc.exe'=999\n'wrong'=40\n'X:/demo.exe'=0");
        assert_eq!(c.bar.app_reveal("demo.EXE"),Some(1));
        assert_eq!(c.bar.app_reveal("abc.exe"),Some(512));
        c.bar.set_app_reveal("Demo.exe",Some(35));
        c.bar.nudge_app_reveal("demo.exe",-1);
        assert_eq!(c.bar.app_reveal_px.len(),2);
        let saved=toml::to_string_pretty(&c).unwrap();
        assert!(!saved.contains("X:/"));
        let mut b=Config::parse(&saved).bar;
        assert_eq!(b.app_reveal("DEMO.exe"),Some(34));
        assert_eq!(b.reveal_px,1);
        b.set_app_reveal("abc.exe",None);
        b.set_app_reveal("DEMO.exe",None);
        assert_eq!(b.max_reveal(),1);
        assert_eq!(b.effective_reveal("demo.exe",false),1);
    }

    #[test]
    fn folders_are_opt_in_independent_of_right_click() {
        for c in [Config::default(),Config::parse(Config::LIZE_DEFAULTS),Config::parse("[look]\ndesk_menu = true")] {
            assert!(!c.look.desk_folders && !c.look.desk_tiles && !c.look.desk_lift && !c.look.desk_popup);
            assert!(c.look.desk_motion && c.look.desk_menu && c.look.desk_expand);
        }
        let old=Config::parse("[look]\ndesk_tiles=true\ndesk_popup=true\ndesk_lift=true");
        assert!(!old.look.desk_folders);
        let mut new=old;
        new.look.desk_folders=true;
        let saved=Config::parse(&toml::to_string(&new).unwrap());
        assert!(saved.look.desk_folders && saved.look.desk_tiles && saved.look.desk_popup);
    }
    #[test]
    fn desktop_menu_migrates_missing_keys_only() {
        let old = Config::parse("[look]\ndesk_motion = false\n[search]\nfiles = false");
        assert!(old.look.desk_menu && old.look.desk_expand && old.search.classic_start);
        assert!(!old.look.desk_motion && !old.search.files);
        let off = Config::parse("[look]\ndesk_menu = false\ndesk_expand = false\n[search]\nclassic_start = false");
        assert!(!off.look.desk_menu && !off.look.desk_expand && !off.search.classic_start);
    }
    #[test]
    fn lize_fresh_profile_is_portable() {
        let cfg = Config::parse(Config::LIZE_DEFAULTS);
        assert_eq!(cfg.bar.reveal_delay(129, false, false), Some(30));
        assert_eq!(cfg.bar.reveal_delay(130, false, false), None);
        assert_eq!(cfg.bar.reveal_delay(3, true, false), None);
        assert_eq!(cfg.bar.reveal_delay(2, true, false), Some(450));
        assert_eq!(cfg.bar.reveal_delay(1, false, true), Some(450));
        assert_eq!(cfg.bar.order.last(), Some(&Island::ShowDesktop));
        assert!(cfg.bar.hide == Hide::Covered && cfg.bar.magnify && cfg.bar.floating_panels);
        assert!(cfg.look.desk_menu && cfg.look.desk_expand && cfg.look.desk_motion && cfg.general.win_key);
        assert!(cfg.search.classic_start && cfg.search.start_chatgpt && !cfg.search.start_claude && !cfg.search.start_gemini);
        assert!(cfg.bar.pins.is_none() && cfg.bar.start_pins.is_none() && cfg.general.name.is_empty());
    }
    #[test]
    fn protect_players_without_hiding_music_or_icons() {
        let mut cfg = Config::parse("[bar]\nreveal_px = 129\nchat_delay_ms = 450\nchat_guard = false");
        let bar=&mut cfg.bar;
        assert!(bar.protects(r"D:\Music\SPOTIFY.EXE") && bar.protects("vlc.exe"));
        assert!(!bar.protects(r"C:\Spotify.exe\player.exe") && !bar.protects("SpotifyHelper.exe"));
        for d in 3..=129 {assert_eq!(bar.control_delay(d,false,false,true),None);}
        for d in 1..=2 {assert_eq!(bar.control_delay(d,false,false,true),Some(450));}
        assert_eq!(bar.control_delay(57,false,false,false),Some(30));
        bar.protect("spotify.exe",false);
        assert!(!bar.protects("Spotify.exe"));
        bar.protect(r"C:\Tools\My Music.exe",true);
        bar.protect("my music.exe",true);
        assert_eq!(bar.edge_apps.iter().filter(|s|s.eq_ignore_ascii_case("My Music.exe")).count(),1);
        assert!(bar.edge_apps.iter().all(|s| !s.contains('\\')));
        let saved=Config::parse(&toml::to_string(&cfg).unwrap());
        assert!(saved.bar.protects("My Music.exe"));
        assert!(!saved.bar.protects("Spotify.exe"));
        assert_eq!(cfg.bar.hidden_apps,saved.bar.hidden_apps);
        assert!(saved.home.media);
        cfg.bar.edge=Edge::Top;
        assert_eq!(cfg.bar.control_delay(57,false,false,true),Some(30));
    }
    #[test]
    fn chat_input_keeps_the_full_distance_for_other_apps() {
        let mut bar = Config::parse("[bar]\nreveal_px = 57").bar;
        assert_eq!(bar.reveal_delay(40, true, false),None);
        assert_eq!(bar.reveal_delay(40, false, true),None);
        assert_eq!(bar.reveal_delay(40, false, false),Some(30));
        assert_eq!(bar.reveal_delay(2, true, false),Some(350));
        bar.reveal_px = 1;
        assert_eq!(bar.reveal_delay(2, true, false),None);
        bar.chat_delay_ms = 550;
        assert_eq!(bar.reveal_delay(1, true, false),Some(550));
        bar.chat_guard = false;
        assert_eq!(bar.reveal_delay(1, true, false),Some(30));
    }
    #[test]
    fn reveal_distance_counts_physical_rows_from_both_edges() {
        let mut c = Config::parse("[bar]\nhide = 'covered'");
        assert_eq!(c.bar.reveal_px, 6);
        assert_eq!(Config::parse("[bar]\nreveal_px = 0").bar.reveal_px, 1);
        assert_eq!(Config::parse("[bar]\nreveal_px = 800").bar.reveal_px, Bar::REVEAL_MAX);
        for px in 1..=Bar::REVEAL_MAX {
            c.bar.reveal_px = px;
            assert_eq!(Bar::reveal_from_slider(c.bar.reveal_position()), px);
            for edge in [Edge::Bottom, Edge::Top] {
                c.bar.edge = edge;
                for offset in -1..=Bar::REVEAL_MAX {
                    let row = if edge == Edge::Bottom { 1079 - offset } else { offset };
                    assert_eq!(c.bar.reveals(c.bar.edge_depth(row, 1080)), (0..px).contains(&offset));
                }
            }
        }
        let saved = Config::parse(&toml::to_string_pretty(&c).unwrap());
        assert_eq!(saved.bar.reveal_px, 512);
        c.bar.nudge_reveal(1);
        assert_eq!(c.bar.reveal_px, 512);
        c.bar.nudge_reveal(-1);
        assert_eq!(c.bar.reveal_px, 511);
        assert_eq!(Config::parse("[bar]\nreveal_px = 57").bar.reveal_px, 57);
        assert!(saved.bar.hide == Hide::Covered);
    }
    #[test]
    fn middle_click_keeps_the_old_default_and_remembers_the_choice() {
        let mut c = Config::parse("[bar]\nmagnify = false");
        assert!(!c.bar.middle_click_closes);
        c.bar.middle_click_closes = true;
        let saved = Config::parse(&toml::to_string_pretty(&c).unwrap());
        assert!(saved.bar.middle_click_closes);
        assert!(!saved.bar.magnify);
    }

    #[test]
    fn input_language_defaults_on_and_respects_opt_out() {
        let mut cfg = Config::parse("[bar]\nall_screens = true");
        assert!(cfg.bar.input_language);
        assert!(Config::parse(Config::LIZE_DEFAULTS).bar.input_language);
        cfg.bar.input_language = false;
        assert!(!Config::parse(&toml::to_string(&cfg).unwrap()).bar.input_language);
    }

    #[test]
    fn round_trip() {
        let mut c = Config::default();
        c.bar.icons.insert("app".into(), "C:\\x.png".into());
        c.weather.town = Some(Town { name: "Łódź".into(), region: "PL".into(), lat: 51.7, lon: 19.4 });
        c.bar.pins = Some(vec!["a".into()]);
        assert!(!Config::parse("[bar]\nall_screens = false").bar.floating_panels);
        c.bar.floating_panels = true;
        assert!(!c.bar.order.contains(&Island::ShowDesktop));
        c.bar.order.push(Island::ShowDesktop);
        assert_eq!(Config::parse(&toml::to_string_pretty(&c).unwrap()), c);
    }

    #[test]
    fn tray_pins_keep_their_order_and_their_place_on_the_bar() {
        let mut c = Config::parse("[bar]\norder = [\"status\", \"pill\", \"apps\"]");
        assert!(c.bar.tray_pins.is_empty() && !c.bar.order.contains(&Island::Tray));
        c.bar.toggle_tray_pin("app:chat:1");
        c.bar.toggle_tray_pin("guid:2222");
        assert_eq!(c.bar.tray_pins, ["app:chat:1", "guid:2222"]);
        assert!(c.bar.order.windows(2).any(|pair| pair == [Island::Tray, Island::Status]));
        assert_eq!(Config::parse(&toml::to_string_pretty(&c).unwrap()), c);
        c.bar.toggle_tray_pin("app:chat:1");
        assert_eq!(c.bar.tray_pins, ["guid:2222"]);
        c.bar.order.rotate_left(1);
        c.bar.toggle_tray_pin("guid:2222");
        c.bar.toggle_tray_pin("app:chat:1");
        assert_eq!(c.bar.order.last(), Some(&Island::Tray));
        assert_eq!(c.bar.order.iter().filter(|i| **i == Island::Tray).count(), 1);
    }
    #[test]
    fn languages_round_trip() {
        for lang in ["auto", "en", "pl", "ru"] {
            let c = Config::parse(&format!("[general]\nlanguage = \"{lang}\"\n"));
            assert_eq!(Config::parse(&toml::to_string_pretty(&c).unwrap()), c);
            assert_eq!(c.general.language, lang);
        }
        assert_eq!(Config::parse("[general]\nlanguage = \"unknown\"\n").general.language, "auto");
    }
    #[test]
    fn one_bad_value_costs_one_value() {
        let c = Config::parse("[look]\ntint = \"lots\"\nglass = \"solid\"\n[general]\nname = \"Ola\"\nsize = \"gigantic\"\n[bar]\norder = [\"cpu\", \"cpu\"]\n");
        assert_eq!((c.look.glass, c.look.tint, c.general.name.as_str(), c.general.size), (Glass::Solid, 0.62, "Ola", Size::Normal));
        for must in [Island::Pill, Island::Apps, Island::Status] {
            assert_eq!(c.bar.order.iter().filter(|i| **i == must).count(), 1);
        }
        assert_eq!(Config::parse("not toml ["), Config::default());
    }
    #[test]
    fn limits_count_down_unless_told_otherwise() {
        let ai = |s: &str| Config::parse(s).ai;
        assert_eq!((ai("").shown(0.25), ai("[ai]\ncount = \"used\"\n").shown(0.25)), (0.75, 0.25));
    }
    #[test]
    fn a_broken_file_is_kept() {
        let p = std::env::temp_dir().join(format!("smooth-{}.toml", std::process::id()));
        std::fs::write(&p, "[look\ntint = 0.5").unwrap();
        assert_eq!(Config::load(&p), Config::default());
        let copy = p.with_extension("broken.toml");
        assert_eq!(std::fs::read_to_string(&copy).unwrap(), "[look\ntint = 0.5");
        let _ = (std::fs::remove_file(p), std::fs::remove_file(copy));
    }
    #[test]
    fn values_are_clamped() {
        let c = Config::parse("[look]\ntint = 9.0\naccent = \"red\"\n[alerts]\nseconds = 0\n");
        assert_eq!((c.look.tint, c.look.accent.as_str(), c.alerts.seconds), (0.95, "", 2));
        assert_eq!(Config::parse("[look]\naccent = \"windows\"\n").look.accent, "windows");
    }
}
