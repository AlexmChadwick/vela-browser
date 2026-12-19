using System;
using System.Collections.Generic;
using System.Linq;

namespace Orion
{
    /// <summary>
    /// Tab and window management: mute, duplicate, close variants, suspend,
    /// and moving tabs between windows. The View supplies the window-level
    /// pieces (creating/closing windows, detaching HWNDs).
    /// </summary>
    public partial class MainWindowViewModel
    {
        /// <summary>Every tab in every group of this window, each once.</summary>
        public IEnumerable<BrowserTab> AllTabs =>
            TabGroups.SelectMany(g => g.Model.FlattenedTabs).Distinct();

        private bool ProtectPinnedTabs() => OrionBackend.GetBoolSetting(_profileId,
            "settings::tabs::prevent_closing_pinned_tabs", "settings::tabs", "prevent_closing_pinned_tabs", true);

        // ---- Mute ----

        /// <summary>
        /// Mutes or unmutes a tab. The state lives on the tab (it survives
        /// suspend and is re-applied to any view created later) and is pushed
        /// to the live view, if any.
        /// </summary>
        public void SetTabMuted(BrowserTab tab, bool muted)
        {
            tab.IsMuted = muted;
            FindTabViewModel(tab)?.NativeWebView?.SetAudioMuted(muted);
        }

        public void ToggleTabMuted(BrowserTab tab) => SetTabMuted(tab, !tab.IsMuted);

        /// <summary>True when there is at least one other tab and all of them are muted.</summary>
        public bool AreOtherTabsMuted(BrowserTab keep)
        {
            bool any = false;
            foreach (BrowserTab t in AllTabs.Where(t => t != keep))
            {
                if (!t.IsMuted)
                    return false;
                any = true;
            }
            return any;
        }

        /// <summary>Mutes (or unmutes) every tab in this window except keep.</summary>
        public void SetOtherTabsMuted(BrowserTab keep, bool muted)
        {
            foreach (BrowserTab t in AllTabs.Where(t => t != keep))
                SetTabMuted(t, muted);
        }

        /// <summary>
        /// Marks the tabs with these database ids as muted (carries mute state
        /// across a move to another window, where tabs are rebuilt from the DB).
        /// </summary>
        public void MuteTabsById(ISet<long> tabIds)
        {
            foreach (BrowserTab t in AllTabs.Where(t => tabIds.Contains(t.Id)))
                t.IsMuted = true;
        }

        // ---- Duplicate ----

        /// <summary>
        /// Duplicates a tab: a new tab with the same URL, title and favicon
        /// (and mute state) right after the original, activated. Pinned
        /// originals yield an unpinned copy at the start of the unpinned tabs.
        /// Back/forward history is not carried over.
        /// </summary>
        public BrowserTab? DuplicateTab(BrowserTab tab)
        {
            if (ActiveGroup == null)
                return null;

            TabGroup group = ActiveGroup.Model;
            long dbId = OrionBackend.CreateTab(group.Id, tab.Url, tab.Title, isPinned: false);
            var copy = new BrowserTab
            {
                Id = dbId,
                Url = tab.Url,
                GroupId = group.Id,
                FaviconImage = tab.FaviconImage,
                IsMuted = tab.IsMuted,
            };
            copy.Title = tab.Title;

            if (tab.IsPinned || !group.TabExists(tab))
            {
                int firstUnpinned = group.Tabs.Count(t => t.IsPinned);
                group.Tabs.Insert(firstUnpinned, copy);
                group.NotifyTreeChanged();
            }
            else
            {
                group.InsertTabAfter(copy, tab);
            }

            // CreateTab appended to the end in the DB; persist the real position.
            BrowserTab? parent = group.FindParentTab(copy);
            IList<BrowserTab> siblings = parent?.Children ?? group.Tabs;
            int index = siblings.IndexOf(copy);
            long beforeTabId = index + 1 < siblings.Count ? siblings[index + 1].Id : 0;
            OrionBackend.MoveTab(copy.Id, group.Id, parent?.Id ?? 0, beforeTabId, false);

            ActiveGroup.ActiveTab = copy;
            return copy;
        }

        // ---- Close variants ----

        /// <summary>
        /// Persists a batch close: one undo step, the database delete, a
        /// recently-closed entry per page, and disposal of per-window state.
        /// The tabs must already be out of the UI tree.
        /// </summary>
        private void RecordClosedTabs(TabGroup group, IReadOnlyCollection<BrowserTab> closed)
        {
            long[] dbIds = [.. closed.Where(t => t.Id != 0 && !t.IsPinned).Select(t => t.Id)];
            if (dbIds.Length > 0)
            {
                OrionBackend.CreateUndoRedoTabStep(group.Id, dbIds);
                OrionBackend.DeleteTabs(dbIds);
            }

            foreach (BrowserTab t in closed)
            {
                if (!t.IsPinned && !string.IsNullOrEmpty(t.Url) && t.Url != "about:blank")
                    OrionBackend.CreateRecentlyClosedTab(_profileId, t.Title, t.Url);
                DisposeTabViewModel(t);
            }
        }

        /// <summary>
        /// Closes every tab left of the given tab in display order (pinned
        /// tabs stay when closing pinned tabs is prevented). The tab itself
        /// is never closed, so the window keeps at least one tab.
        /// </summary>
        /// <returns>The number of tabs closed.</returns>
        public int CloseTabsToTheLeft(BrowserTab tab)
        {
            if (ActiveGroup == null)
                return 0;

            bool protectPinned = ProtectPinnedTabs();
            TabGroup group = ActiveGroup.Model;
            BrowserTab[] flat = [.. group.FlattenedTabs];
            int index = Array.IndexOf(flat, tab);
            if (index <= 0)
                return 0;

            BrowserTab[] toClose = [.. flat.Take(index).Where(t => !(protectPinned && t.IsPinned))];
            if (toClose.Length == 0)
                return 0;

            bool activeClosed = ActiveGroup.ActiveTab is { } active && toClose.Contains(active);
            foreach (BrowserTab t in toClose)
                group.RemoveTab(t);
            if (activeClosed)
                ActiveGroup.ActiveTab = tab;

            RecordClosedTabs(group, toClose);
            return toClose.Length;
        }

        /// <summary>The tab plus its nested tabs, i.e. what Close Tree closes.</summary>
        public static IReadOnlyList<BrowserTab> TreeOf(BrowserTab tab) => [.. TabGroup.TabAndDescendants(tab)];

        /// <summary>
        /// Closes a tab together with all of its nested tabs (unlike CloseTab,
        /// which re-parents children). Pinned tabs are left alone when closing
        /// pinned tabs is prevented.
        /// </summary>
        /// <returns>True if the last tab went away and the window should close.</returns>
        public bool CloseTabTree(BrowserTab tab)
        {
            if (ActiveGroup == null || (tab.IsPinned && ProtectPinnedTabs()))
                return false;

            TabGroup group = ActiveGroup.Model;
            if (!group.TabExists(tab))
                return false;

            bool returnToLastActive = OrionBackend.GetBoolSetting(_profileId,
                "settings::tabs::return_to_last_active_tab_when_closing_current_tab", "settings::tabs",
                "return_to_last_active_tab_when_closing_current_tab", true);

            IReadOnlyList<BrowserTab> tree = TreeOf(tab);
            ActiveGroup.RemoveTabTree(tab, returnToLastActive);
            RecordClosedTabs(group, tree);
            return HandleGroupEmptiedAfterClose(group);
        }

        // ---- Suspend ----

        /// <summary>
        /// A tab can be suspended when it has a live web view and is not the
        /// one on screen. Internal pages have no web view.
        /// </summary>
        public bool CanSuspendTab(BrowserTab tab) =>
            tab != ActiveTab && !tab.IsInternalPage && FindTabViewModel(tab)?.NativeWebView != null;

        /// <summary>
        /// Destroys the tab's web view to free memory. The tab keeps its URL,
        /// title, favicon and mute state and reloads when activated (it is
        /// marked hibernated, like a restored session tab). Back/forward
        /// history of the page is lost.
        /// </summary>
        /// <param name="beforeDispose">Lets the View detach the view's HWND from its host first.</param>
        public bool SuspendTab(BrowserTab tab, Action<NativeWebView>? beforeDispose = null)
        {
            if (!CanSuspendTab(tab))
                return false;

            BrowserTabViewModel vm = _tabViewModels[tab];
            NativeWebView view = vm.NativeWebView!;
            beforeDispose?.Invoke(view);
            view.Dispose();
            vm.NativeWebView = null;
            vm.CanGoBack = false;
            vm.CanGoForward = false;
            tab.IsLoading = false;
            tab.IsPlayingAudio = false;
            tab.IsCrashed = false;
            tab.IsHibernated = true;
            return true;
        }

        /// <returns>The number of tabs suspended.</returns>
        public int SuspendOtherTabs(BrowserTab keep, Action<NativeWebView>? beforeDispose = null)
        {
            int count = 0;
            foreach (BrowserTab t in AllTabs.Where(t => t != keep).ToArray())
            {
                if (SuspendTab(t, beforeDispose))
                    count++;
            }
            return count;
        }

        // ---- Moving tabs between windows ----

        /// <summary>
        /// True when the tab (with its nested tabs) can move to its own window:
        /// it is unpinned, persisted, and not the only tab of its group.
        /// </summary>
        public bool CanMoveTabToNewWindow(BrowserTab tab)
        {
            TabGroupViewModel? source = TabGroups.FirstOrDefault(g => g.Model.TabExists(tab));
            return source != null && !tab.IsPinned && tab.Id != 0
                && source.Model.FlattenedTabs.Count() > TreeOf(tab).Count;
        }

        /// <summary>
        /// Takes a tab and its nested tabs out of this window and re-homes
        /// them, in the database, in a fresh window group the caller opens a
        /// window for (the new window rebuilds the tabs from the DB). No
        /// close is recorded: the tabs are moved, not closed. Views of the
        /// moved tabs are destroyed and reload in the new window.
        /// </summary>
        /// <param name="mutedTabIds">Database ids of the moved tabs that were muted.</param>
        /// <returns>The group to open a window with, or null if the tab cannot move.</returns>
        public OrionBackend.PersistedTabGroup? MoveTabToNewWindowGroup(BrowserTab tab, out HashSet<long> mutedTabIds)
        {
            mutedTabIds = [];
            if (!CanMoveTabToNewWindow(tab))
                return null;

            TabGroupViewModel source = TabGroups.First(g => g.Model.TabExists(tab));
            IReadOnlyList<BrowserTab> tree = TreeOf(tab);
            mutedTabIds = [.. tree.Where(t => t.IsMuted).Select(t => t.Id)];

            long newGroupId = OrionBackend.CreateTabGroupEntry(_profileId, isTabGroup: true, hasUiWindow: true);
            OrionBackend.MoveTab(tab.Id, newGroupId, 0, 0, true);

            bool returnToLastActive = OrionBackend.GetBoolSetting(_profileId,
                "settings::tabs::return_to_last_active_tab_when_closing_current_tab", "settings::tabs",
                "return_to_last_active_tab_when_closing_current_tab", true);
            source.RemoveTabTree(tab, returnToLastActive);
            foreach (BrowserTab t in tree)
                DisposeTabViewModel(t);

            return new OrionBackend.PersistedTabGroup(newGroupId, _profileId, string.Empty,
                IsTabGroup: true, SelectedTabId: tab.Id, HasUiWindow: true,
                IsPrivate: false, KeyboardShortcut: string.Empty);
        }

        /// <summary>
        /// Merge support: moves every unpinned tab of the other window's
        /// unsaved groups (nested tabs travel with their parent) to the end of
        /// this window's active group, re-homing them in the database. Pinned
        /// tabs and saved groups are shared by all windows already. The caller
        /// closes the source window afterwards; its tabs reload here on
        /// activation.
        /// </summary>
        /// <returns>The number of tabs moved.</returns>
        public int AdoptTabsFrom(MainWindowViewModel source)
        {
            if (ActiveGroup == null || source == this)
                return 0;

            TabGroup target = ActiveGroup.Model;
            int moved = 0;
            foreach (TabGroupViewModel sourceGroup in source.TabGroups.Where(g => !g.Model.IsSaved))
            {
                foreach (BrowserTab root in sourceGroup.Model.Tabs.Where(t => !t.IsPinned && t.Id != 0).ToArray())
                {
                    BrowserTab copy = CloneTabTree(root, target.Id);
                    OrionBackend.MoveTab(root.Id, target.Id, 0, 0, true);
                    target.Tabs.Add(copy);
                    moved += TreeOf(copy).Count;
                }
            }
            target.NotifyTreeChanged();
            return moved;
        }

        /// <summary>
        /// Copies a tab tree keeping the database ids (the rows were re-homed,
        /// not duplicated). Copies start without a view, like restored tabs.
        /// </summary>
        private static BrowserTab CloneTabTree(BrowserTab source, long groupId)
        {
            var copy = new BrowserTab
            {
                Id = source.Id,
                Url = source.Url,
                GroupId = groupId,
                FaviconImage = source.FaviconImage,
                IsMuted = source.IsMuted,
                IsHibernated = true,
            };
            copy.Title = source.Title;
            foreach (BrowserTab child in source.Children)
                copy.Children.Add(CloneTabTree(child, groupId));
            return copy;
        }
    }
}
