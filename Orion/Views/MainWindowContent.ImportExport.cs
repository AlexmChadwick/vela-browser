using System;
using System.Collections.Generic;
using System.Text;
using Windows.Security.Credentials.UI;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Orion
{
    public sealed partial class MainWindowContent
    {
        private async System.Threading.Tasks.Task ShowExportBookmarksDialog()
        {
            StorageFile? file = await ShowSaveFilePickerAsync("bookmarks", "HTML", ".html");
            if (file == null)
                return;

            try
            {
                var all = new List<BookmarkEntry>(OrionBackend.GetBookmarkFolders(ViewModel.ActiveProfileId));
                all.AddRange(OrionBackend.GetBookmarks(ViewModel.ActiveProfileId));
                List<BookmarkHtmlNode> tree = BookmarksHtml.FromEntries(all);
                await FileIO.WriteTextAsync(file, BookmarksHtml.Write(tree));

                await PopupDialog.ShowMessageAsync(this, "Export Bookmarks",
                    $"Exported {BookmarksHtml.CountBookmarks(tree)} bookmark(s) to {file.Name}.", closeButton: "OK");
            }
            catch (Exception ex)
            {
                LogError($"Bookmark export failed: {ex.Message}");
                await PopupDialog.ShowMessageAsync(this, "Export Bookmarks",
                    "Failed to export bookmarks.", closeButton: "OK");
            }
        }

        private async System.Threading.Tasks.Task ShowImportBookmarksHtmlDialog()
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads
            };
            picker.FileTypeFilter.Add(".html");
            picker.FileTypeFilter.Add(".htm");
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, Utils.GetWindowHandle(this));

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file == null)
                return;

            try
            {
                string html = await FileIO.ReadTextAsync(file);
                List<BookmarkHtmlNode> nodes = BookmarksHtml.Parse(html);
                if (BookmarksHtml.CountBookmarks(nodes) == 0)
                {
                    await PopupDialog.ShowMessageAsync(this, "Import Bookmarks",
                        "No bookmarks were found in that file.", closeButton: "OK");
                    return;
                }

                long profileId = ViewModel.ActiveProfileId;
                var existing = new List<BookmarkEntry>(OrionBackend.GetBookmarkFolders(profileId));
                existing.AddRange(OrionBackend.GetBookmarks(profileId));

                BookmarkImportResult result = BookmarksImporter.Import(
                    nodes, existing,
                    (name, parent) => OrionBackend.CreateBookmarkFolder(profileId, name, parent),
                    (title, url, parent) => OrionBackend.CreateBookmark(profileId, title, url, parent));
                BookmarksChanged.Notify();

                var message = new StringBuilder();
                message.Append($"Imported {result.BookmarksAdded} bookmark(s) and {result.FoldersAdded} folder(s).");
                if (result.DuplicatesSkipped > 0)
                    message.Append($"\n{result.DuplicatesSkipped} skipped (already present).");
                if (result.Failed > 0)
                    message.Append($"\n{result.Failed} could not be imported.");
                message.Append(result.MergedIntoBar
                    ? $"\nThe file's bookmarks bar was merged into your Bookmarks Bar; everything else is in the \"{BookmarksImporter.ImportedFolderName}\" folder."
                    : $"\nEverything was placed in the \"{BookmarksImporter.ImportedFolderName}\" folder.");

                await PopupDialog.ShowMessageAsync(this, "Import Bookmarks", message.ToString(), closeButton: "OK");
            }
            catch (Exception ex)
            {
                LogError($"Bookmark import failed: {ex.Message}");
                await PopupDialog.ShowMessageAsync(this, "Import Bookmarks",
                    "Failed to import bookmarks.", closeButton: "OK");
            }
        }

        private async System.Threading.Tasks.Task ShowExportPasswordsDialog()
        {
            bool confirmed = await PopupDialog.ShowConfirmAsync(
                this,
                "Export Passwords",
                "The exported file will contain your passwords in plain text, with no encryption. "
                + "Anyone who can open the file can read them. Store it somewhere safe and delete it when you are done.",
                confirmButton: "Export");
            if (!confirmed)
                return;

            // Re-verify the user with Windows Hello / the OS credential prompt when the device supports it.
            try
            {
                UserConsentVerifierAvailability availability = await UserConsentVerifier.CheckAvailabilityAsync();
                if (availability == UserConsentVerifierAvailability.Available)
                {
                    UserConsentVerificationResult verification =
                        await UserConsentVerifierInterop.RequestVerificationForWindowAsync(
                            Utils.GetWindowHandle(this), "Verify it's you to export your Vela passwords");
                    if (verification != UserConsentVerificationResult.Verified)
                    {
                        await PopupDialog.ShowMessageAsync(this, "Export Passwords",
                            "Verification did not succeed. No passwords were exported.", closeButton: "OK");
                        return;
                    }
                }
                else
                {
                    LogWarning($"Password export: Windows verification unavailable ({availability}); relying on confirmation only.");
                }
            }
            catch (Exception ex)
            {
                LogError($"Password export: verification failed: {ex.Message}");
                await PopupDialog.ShowMessageAsync(this, "Export Passwords",
                    "Could not verify your identity. No passwords were exported.", closeButton: "OK");
                return;
            }

            long[] ids = OrionBackend.GetPasswordItemIds(ViewModel.ActiveProfileId);
            if (ids.Length == 0)
            {
                await PopupDialog.ShowMessageAsync(this, "Export Passwords",
                    "There are no saved passwords to export.", closeButton: "OK");
                return;
            }

            StorageFile? file = await ShowSaveFilePickerAsync("passwords", "CSV", ".csv");
            if (file == null)
                return;

            try
            {
                List<PasswordEntry> entries = OrionBackend.GetPasswordEntries(ids);
                await FileIO.WriteTextAsync(file, PasswordCsv.Write(entries));
                await PopupDialog.ShowMessageAsync(this, "Export Passwords",
                    $"Exported {entries.Count} password(s) to {file.Name}.\nThe file is not encrypted; delete it when you are done.",
                    closeButton: "OK");
            }
            catch (Exception ex)
            {
                LogError($"Password export failed: {ex.Message}");
                await PopupDialog.ShowMessageAsync(this, "Export Passwords",
                    "Failed to export passwords.", closeButton: "OK");
            }
        }
    }
}
