using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Orion
{
    /// <summary>
    /// Tab and window management entry points: mute, close variants, suspend,
    /// move to new window, merge windows. The tab-level state changes live in
    /// MainWindowViewModel.TabManagement.cs; this file adds the window-level
    /// pieces (creating/closing windows, detaching views from the host panel).
    /// </summary>
    public sealed partial class MainWindowContent
    {
        // ---- Audio ----

        /// <summary>
        /// Wires a view's audible state into the tab and re-applies the tab's
        /// mute (a suspended or moved tab gets a fresh view). Called from
        /// WireWebViewEvents.
        /// </summary>
        private static void WireAudioState(NativeWebView webView, BrowserTab tab)
        {
            webView.AudioStateChanged += isPlaying => tab.IsPlayingAudio = isPlaying;
            // The engine may have reported during construction, before the
            // subscription above existed.
            tab.IsPlayingAudio = webView.IsPlayingAudio;
            if (tab.IsMuted)
                webView.SetAudioMuted(true);
        }

        private void ToggleMuteActiveTab()
        {
            if (ViewModel.ActiveTab is { } tab)
                ViewModel.ToggleTabMuted(tab);
        }

        // Speaker/muted indicator in a horizontal tab (OrionTabViewItem).
        private void HorizontalTabAudio_Click(object? sender, EventArgs e)
        {
            if (sender is FrameworkElement { Tag: BrowserTab tab })
                ViewModel.ToggleTabMuted(tab);
        }

        // Speaker/muted indicator in a vertical-strip tab.
        private void VerticalTabAudio_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: BrowserTab tab })
                ViewModel.ToggleTabMuted(tab);
        }

        private void ToggleMuteOtherTabs()
        {
            if (ViewModel.ActiveTab is not { } keep)
                return;
            ViewModel.SetOtherTabsMuted(keep, !ViewModel.AreOtherTabsMuted(keep));
        }

        // ---- Windows ----

        /// <summary>
        /// Closes this window. The last window goes through the quit
        /// confirmation in MainWindow.OnWindowClosed. Deferred because the
        /// shortcut can arrive from inside an engine callback.
        /// </summary>
        private void CloseCurrentWindow() => _ = DispatcherQueue.TryEnqueue(() => ParentWindow?.Close());

        /// <summary>
        /// Closes every window of this profile, i.e. quits this profile's
        /// process, so it takes the quit warning path.
        /// </summary>
        private void CloseAllWindows() => _ = DispatcherQueue.TryEnqueue(() => RequestExitAll(quitAllProfiles: false));

        private bool HasOtherWindows() => MainWindow.AllWindows.Any(w => w.MainWindowContent != this);

        /// <summary>
        /// Moves every tab of the profile's other windows into this window's
        /// active group and closes those windows. Moved tabs reload when
        /// activated; pinned tabs and saved groups are shared already.
        /// </summary>
        private void MergeAllWindows()
        {
            if (ViewModel.ActiveGroup == null)
                return;

            MainWindow[] others = [.. MainWindow.AllWindows.Where(w => w.MainWindowContent != this)];
            if (others.Length == 0)
                return;

            foreach (MainWindow other in others)
                _ = ViewModel.AdoptTabsFrom(other.MainWindowContent.ViewModel);
            foreach (MainWindow other in others)
                other.Close();
            ParentWindow?.Activate();
        }

        // ---- Tab moves ----

        /// <summary>Removes the web views of a tab and its nested tabs from the host panel.</summary>
        private void DetachTreeViewsFromHost(BrowserTab tab)
        {
            foreach (BrowserTab t in MainWindowViewModel.TreeOf(tab))
            {
                if (ViewModel.FindTabViewModel(t)?.NativeWebView is { } view)
                    _ = WebViewHost.Remove(view.Hwnd);
            }
        }

        /// <summary>
        /// Moves a tab and its nested tabs to a new window of this profile.
        /// The tabs are re-homed in the database and rebuilt (reloaded) there.
        /// </summary>
        private void MoveTabToNewWindow(BrowserTab tab)
        {
            if (!ViewModel.CanMoveTabToNewWindow(tab))
                return;

            OrionBackend.PersistedTabGroup? group;
            HashSet<long> mutedTabIds = [];
            _suppressTabStripSelection = true;
            try
            {
                DetachTreeViewsFromHost(tab);
                group = ViewModel.MoveTabToNewWindowGroup(tab, out mutedTabIds);
            }
            finally
            {
                _suppressTabStripSelection = false;
            }
            SyncTabStripSelection();
            if (group == null)
                return;

            var window = new MainWindow(ViewModel.ActiveProfile, [group]);
            window.MainWindowContent.ViewModel.MuteTabsById(mutedTabIds);
            window.Activate();
        }

        // ---- Close variants ----

        private void CloseTabsToTheLeft(BrowserTab tab)
        {
            _suppressTabStripSelection = true;
            try { _ = ViewModel.CloseTabsToTheLeft(tab); }
            finally { _suppressTabStripSelection = false; }
            SyncTabStripSelection();
        }

        /// <summary>True when at least one tab precedes the tab in display order.</summary>
        private bool HasTabsToTheLeft(BrowserTab? tab) =>
            tab != null && ViewModel.ActiveGroup?.Model.FlattenedTabCollection.IndexOf(tab) > 0;

        private void CloseTabTree(BrowserTab tab)
        {
            bool closeWindow;
            _suppressTabStripSelection = true;
            try { closeWindow = ViewModel.CloseTabTree(tab); }
            finally { _suppressTabStripSelection = false; }

            if (closeWindow)
                ParentWindow?.Close();
            else
                SyncTabStripSelection();
        }

        // ---- Suspend ----

        private void SuspendTab(BrowserTab tab) =>
            _ = ViewModel.SuspendTab(tab, view => { _ = WebViewHost.Remove(view.Hwnd); });

        private void SuspendOtherTabs(BrowserTab keep) =>
            _ = ViewModel.SuspendOtherTabs(keep, view => { _ = WebViewHost.Remove(view.Hwnd); });

        /// <summary>
        /// Window-menu Suspend Tab: the visible tab cannot be suspended, so
        /// switch to the next tab and suspend the one left behind.
        /// </summary>
        private void SuspendActiveTab()
        {
            if (ViewModel.ActiveTab is not { } tab || tab.IsInternalPage
                || ViewModel.ActiveGroup?.Model.FlattenedTabCollection.Count < 2)
            {
                return;
            }

            SwitchToAdjacentTab(forward: true);
            _ = DispatcherQueue.TryEnqueue(() => SuspendTab(tab));
        }
    }
}
