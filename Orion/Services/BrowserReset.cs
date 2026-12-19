using System;
using System.Collections.Generic;
using System.Linq;

namespace Orion
{
    /// <summary>What the Reset Vela window asked to reset.</summary>
    internal sealed record ResetOptions(
        long ProfileId,
        bool ClearHistory,
        bool RemoveBookmarks,
        bool RemoveReadingList,
        bool RemoveSnapshots,
        bool RemoveDownloads,
        TimeSpan? HistoryOlderThan,
        bool ResetSettings,
        bool ResetWebsiteSettings,
        bool RemoveCookies,
        bool EmptyCache,
        bool EmptyStorage,
        bool RemovePasswords,
        bool RemoveExtensions,
        bool RemovePageTweaks,
        bool CloseWindows)
    {
        /// <summary>True when the reset only takes full effect after a restart.</summary>
        public bool NeedsRestart => ResetSettings || ResetWebsiteSettings || RemovePageTweaks || CloseWindows;
    }

    /// <summary>
    /// Performs Reset Vela on the profile this process hosts. Runs on the UI
    /// thread (the native exports pump the core run loop while they wait).
    /// </summary>
    internal static class BrowserReset
    {
        /// <summary>
        /// Executes the selected resets and returns notes for the parts that
        /// could not be done (shown to the user afterwards).
        /// </summary>
        public static List<string> Run(ResetOptions options)
        {
            var notes = new List<string>();
            long profileId = options.ProfileId;

            Step("history", () =>
            {
                if (!options.ClearHistory)
                    return;
                if (options.HistoryOlderThan is not { } age)
                {
                    OrionBackend.ClearHistory(profileId);
                    return;
                }
                DateTime cutoff = DateTime.Now - age;
                long[] ids = [.. OrionBackend.GetRecentHistory(profileId)
                    .Where(h => h.VisitedAt < cutoff)
                    .Select(h => h.Id.Value)];
                OrionBackend.DeleteHistoryEntries(ids);
            });

            Step("bookmarks", () =>
            {
                if (!options.RemoveBookmarks)
                    return;
                foreach (BookmarkEntry bookmark in OrionBackend.GetBookmarks(profileId))
                    OrionBackend.DeleteBookmark(bookmark.Id);
                foreach (BookmarkEntry folder in OrionBackend.GetBookmarkFolders(profileId).Where(f => !f.IsInternal))
                    OrionBackend.DeleteBookmarkFolder(folder.Id);
                ReadingListChanged.Notify();
                BookmarksChanged.Notify();
            });

            Step("reading list", () =>
            {
                if (!options.RemoveReadingList)
                    return;
                OrionBackend.DeleteReadingListEntries([.. OrionBackend.GetReadingList(profileId).Select(e => e.Id.Value)]);
                ReadingListChanged.Notify();
            });

            if (options.RemoveSnapshots)
                notes.Add("Snapshots were not removed: Vela has no way to delete them yet.");

            Step("downloads", () =>
            {
                if (options.RemoveDownloads)
                    OrionBackend.DeleteDownloads([.. OrionBackend.GetDownloads(profileId).Select(d => d.Id)]);
            });

            Step("passwords", () =>
            {
                if (options.RemovePasswords)
                    OrionBackend.DeletePasswordEntries(OrionBackend.GetPasswordItemIds(profileId));
            });

            Step("extensions", () =>
            {
                if (!options.RemoveExtensions)
                    return;
                foreach (ExtensionEntry extension in OrionBackend.GetInstalledExtensions(profileId))
                    OrionBackend.UninstallExtension(extension.Id);
                ExtensionsChanged.Notify();
            });

            var dataTypes = (options.RemoveCookies ? OrionBackend.WebsiteDataType.Cookies : 0)
                | (options.EmptyCache ? OrionBackend.WebsiteDataType.Cache : 0)
                | (options.EmptyStorage ? OrionBackend.WebsiteDataType.Storage : 0);
            if (dataTypes != 0)
            {
                Step("website data", () =>
                {
                    NativeWebView? view = AnyLiveWebView();
                    if (view == null)
                    {
                        notes.Add("Cookies, cache and site storage were not cleared: no web page is open to run the clear on.");
                        return;
                    }
                    OrionBackend.ClearWebsiteData(view.Hwnd, dataTypes);
                    if (options.EmptyStorage && OrionBackend.IsBlinkEngine)
                        notes.Add("Local storage and databases were not cleared: the Blink engine can't clear them yet.");
                });
            }

            Step("settings", () =>
            {
                // General settings and per-website settings share one table; the
                // scopes keep each checkbox independent.
                if (options.ResetSettings && options.ResetWebsiteSettings)
                    OrionBackend.ResetProfileSettings(profileId, OrionBackend.ResetSettingsScope.All);
                else if (options.ResetSettings)
                    OrionBackend.ResetProfileSettings(profileId, OrionBackend.ResetSettingsScope.General);
                else if (options.ResetWebsiteSettings)
                    OrionBackend.ResetProfileSettings(profileId, OrionBackend.ResetSettingsScope.WebsiteSettings);

                if (options.RemovePageTweaks && !options.ResetWebsiteSettings && !options.ResetSettings)
                    OrionBackend.ResetProfileSettings(profileId, OrionBackend.ResetSettingsScope.PageTweaks);
                else if (options.RemovePageTweaks && options.ResetSettings && !options.ResetWebsiteSettings)
                    OrionBackend.ResetProfileSettings(profileId, OrionBackend.ResetSettingsScope.PageTweaks);
            });

            return notes;

            void Step(string what, Action action)
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    OrionBackend.LogError($"Reset Vela: {what} failed: {ex}");
                    notes.Add($"Could not reset {what}: {ex.Message}");
                }
            }
        }

        private static NativeWebView? AnyLiveWebView()
        {
            foreach (MainWindow window in MainWindow.AllWindows)
            {
                NativeWebView? view = window.MainWindowContent.ViewModel.ActiveTabViewModel?.NativeWebView;
                if (view != null && Win32.IsWindow(view.Hwnd))
                    return view;
            }
            return null;
        }
    }
}
