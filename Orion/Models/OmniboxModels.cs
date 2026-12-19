using System;
using System.Collections.Generic;
using System.Globalization;

namespace Orion
{
    public enum OmniboxSuggestionKind
    {
        /// <summary>"Search Kagi for 'text'" - the default action for non-URL input.</summary>
        Search,
        /// <summary>"Go to url" or a top-hit URL.</summary>
        Navigate,
        SwitchToTab,
        Bookmark,
        History,
        /// <summary>A suggestion returned by the search engine's suggest endpoint.</summary>
        SearchSuggestion,
        /// <summary>"Ask Kagi" - the query with a trailing '?' (Kagi Quick Answer).</summary>
        AskAssistant,
    }

    /// <summary>One row of the address-bar dropdown.</summary>
    public sealed record OmniboxSuggestion
    {
        public required OmniboxSuggestionKind Kind { get; init; }

        /// <summary>Primary line.</summary>
        public string Title { get; init; } = "";

        /// <summary>Secondary line (usually the URL); may be empty.</summary>
        public string Detail { get; init; } = "";

        /// <summary>URL for navigating kinds; the query text for search kinds.</summary>
        public string Target { get; init; } = "";

        /// <summary>Text shown in the address box while this row is keyboard-selected.</summary>
        public string FillText { get; init; } = "";

        /// <summary>The row the inline autocompletion belongs to.</summary>
        public bool IsTopHit { get; init; }

        /// <summary>History rows: every visit row of the address (for Shift+Delete).</summary>
        public IReadOnlyList<long> HistoryEntryIds { get; init; } = [];

        /// <summary>SwitchToTab rows: the BrowserTab.</summary>
        public object? Payload { get; init; }

        public bool CanDelete => Kind == OmniboxSuggestionKind.History && HistoryEntryIds.Count > 0;

        public string Glyph => Kind switch
        {
            OmniboxSuggestionKind.Search or OmniboxSuggestionKind.SearchSuggestion => "",
            OmniboxSuggestionKind.Navigate => "",
            OmniboxSuggestionKind.SwitchToTab => "",
            OmniboxSuggestionKind.Bookmark => "",
            OmniboxSuggestionKind.History => "",
            OmniboxSuggestionKind.AskAssistant => "",
            _ => "",
        };

        /// <summary>Right-aligned action hint.</summary>
        public string Hint => Kind switch
        {
            OmniboxSuggestionKind.SwitchToTab => "Switch to tab",
            OmniboxSuggestionKind.Bookmark => "Bookmark",
            _ => "",
        };
    }

    public sealed record InlineCompletion(string Text, string Url, int CompletionStart)
    {
        /// <summary>The part of Text past what the user typed (the selected tail).</summary>
        public int CompletionLength => Text.Length - CompletionStart;
    }

    public sealed record OpenTabCandidate(string Title, string Url, object Tab);

    public sealed record BookmarkCandidate(string Title, string Url);

    public sealed record HistoryCandidate(
        string Address, string Title, int VisitCount, DateTime LastVisitedUtc, IReadOnlyList<long> EntryIds)
    {
        /// <summary>Parses the core's comma-separated id list; malformed items are skipped.</summary>
        public static IReadOnlyList<long> ParseEntryIds(string? csv)
        {
            if (string.IsNullOrEmpty(csv))
                return [];
            var ids = new List<long>();
            foreach (string part in csv.Split(','))
            {
                if (long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long id))
                    ids.Add(id);
            }
            return ids;
        }
    }

    /// <summary>
    /// Snapshot of the settings::search autocomplete settings plus the selected
    /// engine, taken when an address-bar editing session starts.
    /// </summary>
    public sealed record OmniboxOptions(
        bool TopHits,
        bool SearchEngineSuggestions,
        bool AskAssistant,
        bool History,
        bool Bookmarks,
        bool OpenTabs,
        string EngineName,
        string SearchUrlTemplate,
        string? SuggestUrlTemplate,
        bool EngineIsKagi)
    {
        public const int DefaultMaxRows = 10;
    }
}
