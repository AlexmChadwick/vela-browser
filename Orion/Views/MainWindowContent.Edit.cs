using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Orion
{
    /// <summary>
    /// Edit menu actions, Copy Page URL / Copy URL as Markdown, Use Selection
    /// for Find / Jump to Selection, and Open File. Native Ctrl+C/V/X/Z/A
    /// still reach the page directly (the engines handle those keys
    /// themselves); the menu items only add the mouse path and the
    /// remaining commands, so nothing here is bound to those key combos.
    /// </summary>
    public sealed partial class MainWindowContent
    {
        // The XAML text box (address bar, find box, ...) that had keyboard
        // focus when the main menu opened — once the flyout shows, focus moves
        // into it, so the target has to be captured beforehand. Null = the
        // page owns the edit commands.
        private TextBox? _editTextBox;

        private void CaptureEditTarget() =>
            _editTextBox = FocusManager.GetFocusedElement(XamlRoot) as TextBox;

        /// <summary>
        /// Runs an editing command on the focused XAML text box, or on the
        /// focused frame of the active tab's page.
        /// </summary>
        private void ExecuteEditCommand(WebContextMenuCommand command)
        {
            if (_editTextBox is { XamlRoot: not null } box)
            {
                _ = box.Focus(FocusState.Programmatic);
                switch (command)
                {
                    case WebContextMenuCommand.Undo: box.Undo(); break;
                    case WebContextMenuCommand.Redo: box.Redo(); break;
                    case WebContextMenuCommand.Cut: box.CutSelectionToClipboard(); break;
                    case WebContextMenuCommand.Copy: box.CopySelectionToClipboard(); break;
                    case WebContextMenuCommand.Paste:
                    case WebContextMenuCommand.PasteAndMatchStyle:
                        // Text boxes are plain text: matching style is pasting.
                        box.PasteFromClipboard();
                        break;
                    case WebContextMenuCommand.Delete:
                        if (box.SelectionLength == 0 && box.SelectionStart < box.Text.Length)
                            box.Select(box.SelectionStart, 1);
                        box.SelectedText = "";
                        break;
                    case WebContextMenuCommand.SelectAll: box.SelectAll(); break;
                }
                return;
            }

            NativeWebView? webView = ViewModel.ActiveTabViewModel?.NativeWebView;
            if (webView == null || !Win32.IsWindow(webView.Hwnd))
                return;
            // Win32 focus is in the XAML island after the menu closes; the
            // engine's edit commands act on the focused frame of a focused page.
            _ = Win32.SetFocus(webView.Hwnd);
            webView.ExecuteEditCommand(command);
        }

        private static void SetClipboardText(string text)
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }

        private void CopyPageUrl()
        {
            BrowserTab? tab = ViewModel.ActiveTab;
            if (tab != null && !BrowserTab.IsStartPageUrl(tab.Url) && tab.Url.Length > 0)
                SetClipboardText(tab.Url);
        }

        private void CopyUrlAsMarkdown()
        {
            BrowserTab? tab = ViewModel.ActiveTab;
            if (tab != null && !BrowserTab.IsStartPageUrl(tab.Url) && tab.Url.Length > 0)
                SetClipboardText(MarkdownLink.Format(tab.Title, tab.Url));
        }

        /// <summary>
        /// Makes the page's current selection the find query (like Safari's
        /// "Use Selection for Find"): stored as the shared last query, and run
        /// right away when the find bar is open.
        /// </summary>
        private async void UseSelectionForFind()
        {
            NativeWebView? webView = ViewModel.ActiveTabViewModel?.NativeWebView;
            if (webView == null)
                return;
            string selection = await webView.GetSelectedTextAsync();
            // Only the first line, trimmed: a multi-paragraph selection is no search term.
            int lineEnd = selection.IndexOfAny(['\r', '\n']);
            if (lineEnd >= 0)
                selection = selection[..lineEnd];
            selection = selection.Trim();
            if (selection.Length > 250)
                selection = selection[..250];
            if (selection.Length == 0)
                return;

            s_lastFindQuery = selection;
            if (FindBar.IsOpen)
            {
                FindBar.Open(selection, focus: false);
                webView.FindInPage(selection, forward: true, findNext: false);
            }
        }

        /// <summary>Scrolls the page's current selection into the middle of the view.</summary>
        private void JumpToSelection() =>
            ViewModel.ActiveTabViewModel?.NativeWebView?.ExecuteJavaScript(
                "(function() { var s = window.getSelection(); if (!s || s.rangeCount === 0) return;" +
                " var n = s.getRangeAt(0).startContainer; var el = n.nodeType === 1 ? n : n.parentElement;" +
                " if (el) el.scrollIntoView({ block: 'center', inline: 'nearest' }); })()");

        private static readonly string[] s_openFileExtensions =
        [
            ".html", ".htm", ".xhtml", ".xht", ".shtml", ".svg", ".pdf", ".txt", ".md", ".json", ".xml", ".css", ".js",
            ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".bmp", ".ico",
            ".mp4", ".webm", ".mp3", ".ogg", ".wav",
        ];

        /// <summary>File → Open File...: opens a local document in a new tab.</summary>
        private async Task ShowOpenFileDialog()
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                ViewMode = PickerViewMode.List,
            };
            foreach (string extension in s_openFileExtensions)
                picker.FileTypeFilter.Add(extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Utils.GetWindowHandle(this));

            StorageFile? file = await picker.PickSingleFileAsync();
            if (file == null)
                return;
            OpenLink(ExternalLaunch.FileUrlFromPath(file.Path), OrionBackend.OpenDisposition.NewForegroundTab);
        }

        /// <summary>Edit → Spelling → Check Spelling While Typing.</summary>
        private void ConfigureSpellingToggle(ToggleMenuFlyoutItem item, MenuFlyout menu)
        {
            const string key = "settings::browsing::check_spelling_while_typing";
            item.Click += (s, e) => OrionBackend.SetBoolSetting(ViewModel.ActiveProfileId,
                key, "settings::browsing", "check_spelling_while_typing", item.IsChecked, true);
            menu.Opening += (s, e) =>
            {
                // Only Blink has a spell-checker; WebKit's Windows port has none.
                item.IsEnabled = OrionBackend.IsBlinkEngine;
                item.IsChecked = OrionBackend.IsBlinkEngine && OrionBackend.GetBoolSetting(
                    ViewModel.ActiveProfileId, key, "settings::browsing", "check_spelling_while_typing", true);
            };
        }
    }
}
