//! A dock folder groups real pins only in the view. Start, launch and window ownership still use app ids.
use crate::{config::Bar, tasks::Task};
use std::collections::HashSet;

impl Bar {
    pub fn dock_group(&self, id: &str) -> Option<&[String]> {
        self.dock_folders.iter().find(|g| g.iter().any(|member| member == id)).map(Vec::as_slice)
    }

    /// Group the dragged app with the target. The caller snapshots Windows' pins on the first change.
    pub fn group_dock(&mut self, source: &str, target: &str, order: &[String]) -> bool {
        if !self.folder_drag || source == target || self.dock_group(source).is_some() || [source, target].iter().any(|id| id.trim().is_empty() || self.hidden_apps.iter().any(|h| h == *id)) {
            return false;
        }
        let group: &[String] = if let Some(group) = self.dock_folders.iter_mut().find(|g| g.iter().any(|id| id == target)) {
            group.push(source.to_owned());
            group
        } else {
            self.dock_folders.push(vec![target.to_owned(), source.to_owned()]);
            self.dock_folders.last().unwrap()
        };
        // Only pin these members. Open apps from other monitors may be present in order.
        // Include pins not yet in order as the shell can still be discovering shortcuts.
        let old = self.pins.as_deref().unwrap_or_default();
        let mut pins = Vec::with_capacity(old.len() + 2);
        for id in order.iter().chain(old).chain(group.iter().take(1)) {
            if pins.contains(id) {
                continue;
            }
            if id == &group[0] {
                pins.extend(group.iter().cloned());
            } else if old.contains(id) && !group.contains(id) {
                pins.push(id.clone());
            }
        }
        self.pins = Some(pins);
        true
    }

    pub fn ungroup_dock(&mut self, id: &str) {
        self.dock_folders.retain(|g| !g.iter().any(|member| member == id));
    }

    pub fn detach_dock(&mut self, id: &str) {
        self.dock_folders.retain_mut(|g| {
            g.retain(|member| member != id);
            g.len() >= 2
        });
    }

    /// Unpinning and hiding apps must never leave an inaccessible or duplicate folder.
    pub fn tidy_dock(&mut self) {
        let mut used = HashSet::<String>::new();
        self.dock_folders.retain_mut(|g| {
            let mut local = HashSet::new();
            g.retain(|id| !id.trim().is_empty() && !self.hidden_apps.contains(id) && self.pins.as_ref().is_none_or(|pins| pins.contains(id)) && !used.contains(id) && local.insert(id.clone()));
            if g.len() < 2 {
                return false;
            }
            used.extend(local);
            true
        });
    }

    /// Collapse after per-monitor filtering. A group with no local button must stay absent.
    pub fn dock_tasks(&self, mut tasks: Vec<Task>) -> Vec<Task> {
        for group in &self.dock_folders {
            let Some(leader) = group.first() else { continue };
            let Some(anchor) = tasks.iter().find(|t| t.id == *leader).or_else(|| tasks.iter().find(|t| group.contains(&t.id))) else { continue };
            let anchor = anchor.id.clone();
            let mut windows = Vec::new();
            tasks.retain_mut(|task| {
                if !group.contains(&task.id) {
                    return true;
                }
                windows.append(&mut task.windows);
                task.id == anchor
            });
            if let Some(button) = tasks.iter_mut().find(|t| t.id == anchor) {
                button.id.clone_from(leader);
                button.windows = windows;
                button.pinned = true;
            }
        }
        tasks
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::config::Config;

    fn ids(text: &str) -> Vec<String> {
        text.split_whitespace().map(str::to_owned).collect()
    }

    #[test]
    fn add_to_target_and_persist_only_pinned_apps() {
        let mut cfg = Config::parse("[bar]\npins = ['a', 'b', 'd', 'late']");
        let bar = &mut cfg.bar;
        assert!(bar.folder_drag && bar.dock_folders.is_empty());
        let order = ids("a x b c d e");
        assert!(bar.group_dock("a", "c", &order));
        assert!(bar.group_dock("e", "c", &order));
        assert_eq!(bar.pins.as_ref().unwrap(), &ids("b c a e d late"));
        assert_eq!(bar.dock_group("a").unwrap(), ids("c a e"));
        let restored = Config::parse(&toml::to_string_pretty(&cfg).unwrap());
        assert_eq!(restored.bar, cfg.bar);
    }

    #[test]
    fn invalid_drags_leave_pins_and_groups_unchanged() {
        let mut bar = Bar::default();
        let order = ids("a b c");
        bar.hidden_apps = ids("x");
        assert!(bar.group_dock("a", "b", &order));
        let before = bar.clone();
        for (from, to) in [("b", "c"), ("a", "b"), ("c", "c"), ("", "a"), ("x", "b"), ("c", "x")] {
            assert!(!bar.group_dock(from, to, &order));
        }
        assert_eq!(bar, before);
        bar.folder_drag = false;
        assert!(!bar.group_dock("c", "b", &order));
        assert!(bar.dock_group("b").is_some());
    }

    #[test]
    fn detach_promotes_the_next_app_and_ungroup_keeps_pins() {
        let mut bar = Bar { pins: Some(ids("a b c d e")), dock_folders: vec![ids("a b c"), ids("d e")], ..Default::default() };
        bar.detach_dock("a");
        assert_eq!(bar.dock_group("c").unwrap(), ids("b c"));
        bar.detach_dock("c");
        assert!(bar.dock_group("b").is_none());
        bar.ungroup_dock("e");
        assert!(bar.dock_folders.is_empty());
        assert_eq!(bar.pins.unwrap(), ids("a b c d e"));
    }

    #[test]
    fn repair_hidden_unpinned_duplicate_or_orphaned_members() {
        let mut cfg = Config::default();
        cfg.bar.pins = Some(ids("a b c d e"));
        cfg.bar.dock_folders = vec![ids("a a"), ids("a b b c"), ids("c d e removed"), vec![]];
        cfg.bar.hidden_apps = ids("a");
        cfg.repair();
        assert_eq!(cfg.bar.dock_folders, [ids("b c"), ids("d e")]);
        cfg.bar.pins = Some(ids("c e"));
        cfg.repair();
        assert!(cfg.bar.dock_folders.is_empty());
    }

    #[test]
    fn anchor_on_target_with_local_windows_only() {
        let bar = Bar { dock_folders: vec![ids("c a")], ..Default::default() };
        let task = |id: &str, windows: &[isize]| Task { id: id.into(), windows: windows.to_vec(), pinned: true };
        let tasks = vec![task("a", &[1, 2]), task("b", &[3]), task("c", &[4])];
        assert_eq!(bar.dock_tasks(tasks.clone()), [task("b", &[3]), task("c", &[1, 2, 4])]);
        assert_eq!(bar.dock_tasks(crate::tasks::only(&tasks, false, |h| h == 2)), [task("c", &[2])]);
        assert_eq!(bar.dock_tasks(crate::tasks::only(&tasks, false, |h| h == 3)), [task("b", &[3])]);
        assert_eq!(tasks[0].windows, [1, 2]);
    }
}
