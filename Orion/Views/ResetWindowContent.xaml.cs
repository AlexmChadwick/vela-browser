using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Orion
{
    public sealed partial class ResetWindowContent : UserControl
    {
        internal UIElement TitleBarElement => AppTitleBar;
        internal Window? ParentWindow { get; set; }

        /// <summary>The profile the Reset window was opened for (this process's profile).</summary>
        internal long ProfileId { get; set; }

        public ResetWindowContent()
        {
            InitializeComponent();
            ThemeService.Register(this);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e) => ParentWindow?.Close();

        private static TimeSpan? OlderThanFromIndex(int index) => index switch
        {
            0 => TimeSpan.FromDays(1),
            1 => TimeSpan.FromDays(7),
            2 => TimeSpan.FromDays(30),
            3 => TimeSpan.FromDays(365),
            _ => null, // All Time
        };

        private ResetOptions ReadOptions() => new(
            ProfileId,
            ClearHistory: ClearHistoryCheck.IsChecked == true,
            RemoveBookmarks: RemoveBookmarksCheck.IsChecked == true,
            RemoveReadingList: RemoveReadingListCheck.IsChecked == true,
            RemoveSnapshots: RemoveSnapshotsCheck.IsChecked == true,
            RemoveDownloads: RemoveDownloadsCheck.IsChecked == true,
            HistoryOlderThan: OlderThanFromIndex(OlderThanCombo.SelectedIndex),
            ResetSettings: ResetSettingsCheck.IsChecked == true,
            ResetWebsiteSettings: ResetWebsiteSettingsCheck.IsChecked == true,
            RemoveCookies: RemoveCookiesCheck.IsChecked == true,
            EmptyCache: EmptyCacheCheck.IsChecked == true,
            EmptyStorage: EmptyStorageCheck.IsChecked == true,
            RemovePasswords: RemovePasswordsCheck.IsChecked == true,
            RemoveExtensions: RemoveExtensionsCheck.IsChecked == true,
            RemovePageTweaks: RemovePageTweaksCheck.IsChecked == true,
            CloseWindows: CloseWindowsCheck.IsChecked == true);

        private async void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            ResetOptions options = ReadOptions();

            bool confirmed = await PopupDialog.ShowConfirmAsync(
                this,
                "Reset Vela",
                "The selected items will be removed permanently. This cannot be undone.",
                confirmButton: "Reset");
            if (!confirmed)
                return;

            ResetButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            List<string> notes = BrowserReset.Run(options);
            ResetButton.IsEnabled = true;
            CancelButton.IsEnabled = true;

            string message = "Vela has been reset." + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : "");
            if (!options.NeedsRestart)
            {
                _ = await PopupDialog.ShowMessageAsync(this, "Reset Vela", message, closeButton: "OK");
                ParentWindow?.Close();
                return;
            }

            // Settings are read at startup, and "Close all windows" means a fresh start.
            message += "\n\nVela needs to restart to finish.";
            PopupDialogResult choice = await PopupDialog.ShowMessageAsync(
                this, "Reset Vela", message, primaryButton: "Restart Vela", closeButton: "Later");
            ParentWindow?.Close();
            if (choice == PopupDialogResult.Primary)
                RestartVela();
        }

        /// <summary>
        /// Starts a new Vela once this process has released the profile's
        /// single-instance claim (a direct launch now would just forward to us
        /// and exit), then quits.
        /// </summary>
        private void RestartVela()
        {
            if (Environment.ProcessPath is string exe)
            {
                try
                {
                    // The short ping is the delay: ExitAll below releases the claim.
                    _ = Process.Start(new ProcessStartInfo("cmd.exe",
                        $"/c ping -n 3 127.0.0.1 >nul & start \"\" \"{exe}\" --profile={ProfileId}")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                    });
                }
                catch (Exception ex)
                {
                    OrionBackend.LogError($"Reset Vela: could not schedule the restart: {ex.Message}");
                    return;
                }
            }
            MainWindow.ExitAll();
        }
    }
}
