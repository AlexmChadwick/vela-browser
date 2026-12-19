using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;

namespace Orion
{
    /// <summary>
    /// Address-bar suggestions ("omnibox"): the dropdown under the address box,
    /// inline URL autocompletion, keyboard/mouse handling. Row assembly and ranking
    /// are pure (Models/OmniboxRanking.cs); this file gathers inputs (open tabs,
    /// bookmarks, async history, debounced search suggestions) and drives the UI.
    /// </summary>
    public sealed partial class MainWindowContent
    {
        private const int OmniboxHistoryLimit = 60;
        private static readonly TimeSpan OmniboxSuggestDebounce = TimeSpan.FromMilliseconds(150);

        private readonly SearchSuggestClient _suggestClient = new();

        // Settings snapshot for the current editing session (null = not editing).
        private OmniboxOptions? _omniOptions;

        // Text bookkeeping. _omniLastText is the box content as we last saw or
        // set it: TextChanged is asynchronous, so "text == _omniLastText" is how
        // our own programmatic sets are told apart from user edits.
        private string _omniLastText = "";
        private string _omniTyped = "";          // what the user typed, without inline completion
        private bool _omniAllowInline;
        private bool _omniSkipInlineOnce;        // set by Paste
        private InlineCompletion? _omniInline;

        private List<OmniboxSuggestion> _omniRows = [];
        private int _omniSelected = -1;
        private bool _omniNavigated;             // user moved the selection; freeze async refreshes

        private IReadOnlyList<HistoryCandidate> _omniHistory = [];
        private string _omniHistoryTerm = "";
        private IReadOnlyList<string> _omniSuggestions = [];
        private string _omniSuggestionsQuery = "";
        private List<BookmarkCandidate>? _omniBookmarks;

        private CancellationTokenSource? _omniHistoryCts;
        private CancellationTokenSource? _omniSuggestCts;

        private (int Start, int Length)? _omniSavedSelection;

        private void InitializeOmnibox()
        {
            BookmarksChanged.Changed += () => _omniBookmarks = null;
            OmniboxDropdown.RowInvoked += row => ActivateOmniboxRow(row, newTab: false);
            OmniboxDropdown.BackgroundClicked += OnOmniboxBackgroundClicked;
        }

        // ------------------------------------------------------------- text access

        /// <summary>
        /// Sets the address box text from the app (tab switch, navigation, page URL
        /// change) and dismisses any suggestion session.
        /// </summary>
        internal void SetAddressBarText(string text)
        {
            CloseOmnibox();
            if (AddressBarTextBox.Text != text)
                AddressBarTextBox.Text = text;
            _omniLastText = text;
        }

        // Programmatic set while the session stays open (selection, completion, Esc).
        private void SetOmniboxBoxText(string text)
        {
            if (AddressBarTextBox.Text != text)
                AddressBarTextBox.Text = text;
            _omniLastText = text;
        }

        private void AddressBarTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            _omniLastText = AddressBarTextBox.Text;
            if (_omniSavedSelection is { } saved)
            {
                _omniSavedSelection = null;
                AddressBarTextBox.Select(saved.Start, saved.Length);
            }
            else
            {
                AddressBarTextBox.SelectAll();
            }
        }

        private void AddressBarTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // Clicking a row focuses the dropdown's own window briefly; the click
            // is still delivered, so keep the session while the pointer is over it.
            if (OmniboxDropdown.IsOpen && OmniboxDropdown.IsPointerOver)
            {
                _omniSavedSelection = (AddressBarTextBox.SelectionStart, AddressBarTextBox.SelectionLength);
                return;
            }
            CloseOmnibox();
        }

        private void OnOmniboxBackgroundClicked()
        {
            if (OmniboxDropdown.IsOpen && AddressBarTextBox.FocusState == FocusState.Unfocused)
                _ = AddressBarTextBox.Focus(FocusState.Programmatic);
        }

        private void AddressBarTextBox_Paste(object sender, TextControlPasteEventArgs e) =>
            _omniSkipInlineOnce = true;

        private void AddressBarTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string text = AddressBarTextBox.Text;
            if (text == _omniLastText)
                return; // our own programmatic change, or no change
            bool deletion = OmniboxRanking.IsDeletion(_omniLastText, text);
            _omniLastText = text;

            // Edits made while the box is not focused are not typing (page-driven URL updates).
            if (AddressBarTextBox.FocusState == FocusState.Unfocused)
                return;

            OmniboxOptions options = _omniOptions ??= LoadOmniboxOptions();

            _omniTyped = text;
            _omniNavigated = false;
            _omniAllowInline = !deletion && !_omniSkipInlineOnce
                && AddressBarTextBox.SelectionStart == text.Length
                && AddressBarTextBox.SelectionLength == 0;
            _omniSkipInlineOnce = false;

            if (string.IsNullOrWhiteSpace(text))
            {
                CloseOmnibox(keepOptions: true);
                return;
            }

            StartOmniboxHistoryQuery(text, options);
            StartOmniboxSuggestQuery(text, options);
            RebuildOmnibox();
        }

        // -------------------------------------------------------------- data sources

        private OmniboxOptions LoadOmniboxOptions()
        {
            long pid = ViewModel.ActiveProfileId;
            bool Get(string name) => OrionBackend.GetBoolSetting(pid,
                $"settings::search::{name}", "settings::search", name, true);

            SearchEngineInfo engine = ViewModel.GetSearchEngine();
            return new OmniboxOptions(
                TopHits: Get("autocomplete_top_hits"),
                SearchEngineSuggestions: Get("autocomplete_search_engines"),
                AskAssistant: Get("autocomplete_ask_fastgpt"),
                History: Get("autocomplete_history"),
                Bookmarks: Get("autocomplete_bookmarks"),
                OpenTabs: Get("autocomplete_open_tabs"),
                EngineName: engine.Name,
                SearchUrlTemplate: engine.UrlTemplate,
                SuggestUrlTemplate: engine.SuggestionUrlTemplate,
                EngineIsKagi: engine == SearchEngines.ByEngine[SearchEngine.kagi]);
        }

        private List<OpenTabCandidate> CollectOpenTabs(OmniboxOptions options)
        {
            if (!options.OpenTabs)
                return [];
            BrowserTab? active = ViewModel.ActiveTab;
            return [.. ViewModel.TabGroups
                .SelectMany(g => g.Model.FlattenedTabs)
                .Where(t => t != active && !t.IsCrashed)
                .Select(t => new OpenTabCandidate(t.Title, t.Url, t))];
        }

        private List<BookmarkCandidate> GetBookmarkCandidates(OmniboxOptions options)
        {
            if (!options.Bookmarks)
                return [];
            if (_omniBookmarks == null)
            {
                try
                {
                    _omniBookmarks = [.. OrionBackend.GetBookmarks(ViewModel.ActiveProfileId)
                        .Where(b => !b.IsFolder && !string.IsNullOrEmpty(b.Url))
                        .Select(b => new BookmarkCandidate(b.Title, b.Url))];
                }
                catch (Exception ex)
                {
                    OrionBackend.LogWarning($"Omnibox: loading bookmarks failed: {ex.Message}");
                    _omniBookmarks = [];
                }
            }
            return _omniBookmarks;
        }

        // History lookup: asynchronous and not debounced (a local, off-thread
        // query). Earlier results stay usable while the typed text still contains
        // the term they were fetched for - the ranking re-filters them.
        private void StartOmniboxHistoryQuery(string text, OmniboxOptions options)
        {
            _omniHistoryCts?.Cancel();
            _omniHistoryCts = null;

            string trimmed = text.Trim();
            OmniboxInputKind kind = OmniboxInput.Classify(trimmed);
            if (!options.History || kind is OmniboxInputKind.Empty or OmniboxInputKind.InternalPage or OmniboxInputKind.FilePath)
            {
                _omniHistory = [];
                _omniHistoryTerm = "";
                return;
            }

            string term = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .OrderByDescending(t => t.Length).First();
            if (term.Equals(_omniHistoryTerm, StringComparison.OrdinalIgnoreCase))
                return; // same lookup already served

            var cts = new CancellationTokenSource();
            _omniHistoryCts = cts;
            _ = RunOmniboxHistoryQueryAsync(term, cts);
        }

        private async Task RunOmniboxHistoryQueryAsync(string term, CancellationTokenSource cts)
        {
            try
            {
                IReadOnlyList<HistoryCandidate> result = await OrionBackend.SearchHistorySuggestionsAsync(
                    ViewModel.ActiveProfileId, term, OmniboxHistoryLimit, cts.Token);
                if (cts.IsCancellationRequested || _omniOptions == null)
                    return;
                _omniHistory = result;
                _omniHistoryTerm = term;
                if (!_omniNavigated)
                    RebuildOmnibox();
            }
            catch (OperationCanceledException)
            {
                // superseded
            }
            catch (Exception ex)
            {
                OrionBackend.LogWarning($"Omnibox: history lookup failed: {ex.Message}");
            }
        }

        private IReadOnlyList<HistoryCandidate> CurrentOmniboxHistory(string text) =>
            _omniHistoryTerm.Length > 0 && text.Contains(_omniHistoryTerm, StringComparison.OrdinalIgnoreCase)
                ? _omniHistory
                : [];

        // Search suggestions: only when the setting is on and the text is plain
        // search text (never URLs, paths, internal pages or credential-like
        // text); debounced, cancellable, cached per query.
        private void StartOmniboxSuggestQuery(string text, OmniboxOptions options)
        {
            _omniSuggestCts?.Cancel();
            _omniSuggestCts = null;

            string query = text.Trim();
            if (!options.SearchEngineSuggestions
                || options.SuggestUrlTemplate is not { } template
                || !OmniboxInput.AllowsRemoteSuggestions(query))
            {
                _omniSuggestions = [];
                _omniSuggestionsQuery = "";
                return;
            }

            IReadOnlyList<string>? cached = _suggestClient.TryGetCached(template, query);
            if (cached != null)
            {
                _omniSuggestions = cached;
                _omniSuggestionsQuery = query;
                return;
            }

            var cts = new CancellationTokenSource();
            _omniSuggestCts = cts;
            _ = RunOmniboxSuggestQueryAsync(template, query, cts);
        }

        private async Task RunOmniboxSuggestQueryAsync(string template, string query, CancellationTokenSource cts)
        {
            try
            {
                await Task.Delay(OmniboxSuggestDebounce, cts.Token);
                IReadOnlyList<string> items = await _suggestClient.GetAsync(template, query, cts.Token);
                if (cts.IsCancellationRequested || _omniOptions == null)
                    return;
                _omniSuggestions = items;
                _omniSuggestionsQuery = query;
                if (!_omniNavigated)
                    RebuildOmnibox();
            }
            catch (OperationCanceledException)
            {
                // superseded or closed
            }
            catch (Exception ex)
            {
                OrionBackend.LogWarning($"Omnibox: suggestions failed: {ex.Message}");
            }
        }

        // Previous suggestions stay visible only while the text extends their query.
        private IReadOnlyList<string> CurrentOmniboxSuggestions(string text) =>
            _omniSuggestionsQuery.Length > 0
            && text.Trim().StartsWith(_omniSuggestionsQuery, StringComparison.OrdinalIgnoreCase)
                ? _omniSuggestions
                : [];

        // ----------------------------------------------------------------- rendering

        private void RebuildOmnibox()
        {
            if (_omniOptions is not { } options || AddressBarTextBox.FocusState == FocusState.Unfocused)
                return;

            string text = _omniTyped;
            OmniboxResult result = OmniboxRanking.Build(
                text, options,
                CollectOpenTabs(options),
                GetBookmarkCandidates(options),
                CurrentOmniboxHistory(text),
                CurrentOmniboxSuggestions(text),
                DateTime.UtcNow,
                _omniAllowInline);

            _omniRows = [.. result.Rows];
            _omniSelected = _omniRows.Count > 0 ? 0 : -1;
            InlineCompletion? previousInline = _omniInline;
            _omniInline = result.Inline;

            ApplyOmniboxInline(previousInline);

            if (_omniRows.Count == 0)
                OmniboxDropdown.Close();
            else
                OmniboxDropdown.Show(AddressBarContainer, _omniRows, _omniSelected);
        }

        // Shows the completion as selected tail text the user can type over,
        // accept with End/Right/Enter, or delete.
        private void ApplyOmniboxInline(InlineCompletion? previous)
        {
            string current = AddressBarTextBox.Text;
            bool boxIsOurs = current == _omniTyped || (previous != null && current == previous.Text);
            if (!boxIsOurs)
                return; // the user typed on; a newer edit will rebuild

            if (_omniInline is { } inline)
            {
                SetOmniboxBoxText(inline.Text);
                AddressBarTextBox.Select(inline.CompletionStart, inline.CompletionLength);
            }
            else if (previous != null && current != _omniTyped)
            {
                SetOmniboxBoxText(_omniTyped);
                AddressBarTextBox.Select(_omniTyped.Length, 0);
            }
        }

        private void CloseOmnibox(bool keepOptions = false)
        {
            _omniHistoryCts?.Cancel();
            _omniHistoryCts = null;
            _omniSuggestCts?.Cancel();
            _omniSuggestCts = null;

            OmniboxDropdown.Close();
            _omniRows = [];
            _omniSelected = -1;
            _omniNavigated = false;
            _omniInline = null;
            _omniAllowInline = false;
            _omniHistory = [];
            _omniHistoryTerm = "";
            _omniSuggestions = [];
            _omniSuggestionsQuery = "";
            if (!keepOptions)
                _omniOptions = null;
        }

        // ------------------------------------------------------------------ keyboard

        /// <summary>Returns true when the key was consumed by the omnibox.</summary>
        private bool HandleOmniboxKey(KeyRoutedEventArgs e)
        {
            VirtualKeyModifiers mods = GetCurrentCtrlShiftModifiers();
            bool ctrl = mods.HasFlag(VirtualKeyModifiers.Control);
            bool shift = mods.HasFlag(VirtualKeyModifiers.Shift);
            bool alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            bool open = OmniboxDropdown.IsOpen && _omniRows.Count > 0;

            switch (e.Key)
            {
                case VirtualKey.Enter:
                    CommitOmnibox(ctrl, alt);
                    return true;

                case VirtualKey.Down when !ctrl && !alt:
                    if (!open && !string.IsNullOrWhiteSpace(AddressBarTextBox.Text)
                        && AddressBarTextBox.FocusState != FocusState.Unfocused)
                    {
                        // Reopen after Esc (Chrome behaviour).
                        _omniOptions ??= LoadOmniboxOptions();
                        _omniTyped = AddressBarTextBox.Text;
                        _omniAllowInline = false;
                        StartOmniboxHistoryQuery(_omniTyped, _omniOptions);
                        StartOmniboxSuggestQuery(_omniTyped, _omniOptions);
                        RebuildOmnibox();
                        return true;
                    }
                    if (!open)
                        return false;
                    MoveOmniboxSelection(+1);
                    return true;

                case VirtualKey.Up when !ctrl && !alt:
                    if (!open)
                        return false;
                    MoveOmniboxSelection(-1);
                    return true;

                case VirtualKey.Tab when !ctrl && !alt && open:
                    MoveOmniboxSelection(shift ? -1 : +1);
                    return true;

                case VirtualKey.Delete when shift && open:
                    return DeleteSelectedOmniboxHistory();

                case VirtualKey.Escape:
                    if (open)
                    {
                        // Restore what the user typed, then close.
                        SetOmniboxBoxText(_omniTyped);
                        AddressBarTextBox.Select(_omniTyped.Length, 0);
                        CloseOmnibox();
                        return true;
                    }
                    if (ViewModel.ActiveTab is { } tab
                        && AddressBarTextBox.Text != BrowserTab.AddressBarTextForUrl(tab.Url))
                    {
                        SetAddressBarText(BrowserTab.AddressBarTextForUrl(tab.Url));
                        AddressBarTextBox.SelectAll();
                        return true;
                    }
                    return false;

                case VirtualKey.V when ctrl && shift:
                    _ = PasteAndGoAsync();
                    return true;

                default:
                    return false;
            }
        }

        private void MoveOmniboxSelection(int delta)
        {
            int count = _omniRows.Count;
            if (count == 0)
                return;

            int next = _omniSelected + delta;
            if (next >= count)
                next = 0;
            else if (next < 0)
                next = count - 1;

            _omniSelected = next;
            _omniNavigated = true;
            OmniboxSuggestion row = _omniRows[next];

            // Like other browsers, the box shows the highlighted row.
            SetOmniboxBoxText(row.FillText);
            AddressBarTextBox.Select(row.FillText.Length, 0);
            OmniboxDropdown.SetSelectedIndex(next);
        }

        private bool DeleteSelectedOmniboxHistory()
        {
            if (_omniSelected < 0 || _omniSelected >= _omniRows.Count)
                return false;
            OmniboxSuggestion row = _omniRows[_omniSelected];
            if (!row.CanDelete)
                return false;

            // A user-initiated one-off; the export waits for the core to finish.
            OrionBackend.DeleteHistoryEntries([.. row.HistoryEntryIds]);

            string key = OmniboxRanking.UrlKey(row.Target);
            _omniHistory = [.. _omniHistory.Where(h => OmniboxRanking.UrlKey(h.Address) != key)];

            int keep = _omniSelected;
            _omniNavigated = false;
            _omniAllowInline = false;
            RebuildOmnibox();

            if (_omniRows.Count > 0)
            {
                _omniSelected = Math.Min(keep, _omniRows.Count - 1);
                _omniNavigated = true;
                OmniboxSuggestion now = _omniRows[_omniSelected];
                SetOmniboxBoxText(now.FillText);
                AddressBarTextBox.Select(now.FillText.Length, 0);
                OmniboxDropdown.SetSelectedIndex(_omniSelected);
            }
            return true;
        }

        // ------------------------------------------------------------------- commit

        private void CommitOmnibox(bool ctrl, bool alt)
        {
            string text = AddressBarTextBox.Text;
            // Ignore Enter on an empty address bar (e.g. the start page) instead of
            // running an empty search.
            if (string.IsNullOrWhiteSpace(text))
                return;

            string searchTemplate = _omniOptions?.SearchUrlTemplate ?? ViewModel.GetSearchUrlTemplate();
            OmniboxSuggestion? row = OmniboxDropdown.IsOpen && _omniSelected >= 0 && _omniSelected < _omniRows.Count
                ? _omniRows[_omniSelected]
                : null;

            if (ctrl && !_omniNavigated
                && OmniboxInput.ToCtrlEnterUrl(_omniInline != null ? _omniTyped : text) is { } wrapped)
            {
                OpenFromOmnibox(wrapped, alt);
                return;
            }

            if (row != null)
            {
                ActivateOmniboxRow(row, alt, searchTemplate);
                return;
            }

            OpenFromOmnibox(OmniboxInput.ToNavigationUrl(text, searchTemplate), alt);
        }

        private void ActivateOmniboxRow(OmniboxSuggestion row, bool newTab, string? searchTemplate = null)
        {
            searchTemplate ??= _omniOptions?.SearchUrlTemplate ?? ViewModel.GetSearchUrlTemplate();

            switch (row.Kind)
            {
                case OmniboxSuggestionKind.SwitchToTab:
                    CloseOmnibox();
                    if (row.Payload is BrowserTab tab)
                        SwitchToOmniboxTab(tab);
                    return;

                case OmniboxSuggestionKind.Search:
                case OmniboxSuggestionKind.SearchSuggestion:
                case OmniboxSuggestionKind.AskAssistant:
                    OpenFromOmnibox(OmniboxInput.ToSearchUrl(row.Target, searchTemplate), newTab);
                    return;

                default:
                    OpenFromOmnibox(row.Target, newTab);
                    return;
            }
        }

        private void OpenFromOmnibox(string url, bool newTab)
        {
            CloseOmnibox();
            if (newTab)
            {
                _ = ViewModel.CreateNewTab(url);
                return;
            }
            NavigateToUrl(url);
        }

        private void SwitchToOmniboxTab(BrowserTab tab)
        {
            TabGroupViewModel? group = ViewModel.TabGroups.FirstOrDefault(g => g.Model.TabExists(tab));
            if (group == null)
                return;
            ViewModel.SelectTabGroup(group.Model);
            ViewModel.SwitchToTab(tab);
            SetAddressBarText(BrowserTab.AddressBarTextForUrl(tab.Url));
        }

        // Ctrl+Shift+V: navigate to the clipboard text without touching the box.
        private async Task PasteAndGoAsync()
        {
            try
            {
                Windows.ApplicationModel.DataTransfer.DataPackageView content =
                    Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                if (!content.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                    return;

                string clip = await content.GetTextAsync();
                string? line = clip.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault();
                if (string.IsNullOrWhiteSpace(line))
                    return;

                OpenFromOmnibox(OmniboxInput.ToNavigationUrl(line, ViewModel.GetSearchUrlTemplate()), newTab: false);
            }
            catch (Exception ex)
            {
                OrionBackend.LogWarning($"Omnibox: paste and go failed: {ex.Message}");
            }
        }
    }
}
