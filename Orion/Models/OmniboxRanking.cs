using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Orion
{
    public sealed record OmniboxResult(IReadOnlyList<OmniboxSuggestion> Rows, InlineCompletion? Inline)
    {
        public static readonly OmniboxResult Empty = new([], null);
    }

    /// <summary>
    /// Matching, frecency ranking, inline-completion and row assembly for the
    /// address-bar dropdown. Pure: all inputs are passed in, nothing is read
    /// from settings or the backend.
    /// </summary>
    public static partial class OmniboxRanking
    {
        /// <summary>Score given to a bookmark when picking the inline completion.</summary>
        public const double BookmarkInlineScore = 250;

        private const int MaxTabRows = 2;
        private const int MaxBookmarkRows = 3;
        private const int MaxHistoryRows = 4;
        private const int MaxSuggestionRows = 5;

        [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*://")]
        private static partial Regex SchemeRegex();

        // ------------------------------------------------------------- frecency

        /// <summary>
        /// Frecency of a history address: a recency weight (Firefox-style
        /// buckets) scaled by log-damped visit count. typedCount is the number of
        /// times the user typed the address (a 50% bonus each, up to 5); the core
        /// history store records no typed-ness, so callers currently pass 0.
        /// </summary>
        public static double Frecency(int visitCount, DateTime lastVisitedUtc, DateTime nowUtc, int typedCount = 0)
        {
            if (visitCount <= 0)
                return 0;
            double ageDays = Math.Max(0, (nowUtc - lastVisitedUtc).TotalDays);
            double weight = ageDays switch
            {
                <= 4 => 100,
                <= 14 => 70,
                <= 31 => 50,
                <= 90 => 30,
                _ => 10,
            };
            double typedBonus = 1.0 + (0.5 * Math.Clamp(typedCount, 0, 5));
            return weight * (1.0 + Math.Log(visitCount)) * typedBonus;
        }

        // -------------------------------------------------------------- URL keys

        /// <summary>Scheme and trailing slash removed ("https://a.com/x/" -> "a.com/x").</summary>
        public static string StripScheme(string url)
        {
            string s = SchemeRegex().Replace(url.Trim(), "");
            return s.TrimEnd('/');
        }

        /// <summary>Identity of a page for de-duplication: no scheme, "www.", fragment or trailing slash; lower-case.</summary>
        public static string UrlKey(string url)
        {
            string s = StripScheme(url);
            int hash = s.IndexOf('#');
            if (hash >= 0)
                s = s[..hash];
            if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                s = s[4..];
            return s.TrimEnd('/').ToLowerInvariant();
        }

        /// <summary>Pages that must never be suggested (blank/new-tab pages, script and data URLs).</summary>
        public static bool IsSuggestibleUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;
            string u = url.Trim();
            string[] banned = ["about:", "data:", "javascript:", "blob:", "view-source:", BrowserTab.StartPageUrl];
            return !banned.Any(b => u.StartsWith(b, StringComparison.OrdinalIgnoreCase));
        }

        // -------------------------------------------------------------- matching

        /// <summary>
        /// 0 = no match (some term absent from url and title); otherwise the weakest
        /// term's tier: 3 host prefix, 2 word start in title/url, 1 substring.
        /// </summary>
        public static int MatchQuality(string text, string url, string title)
        {
            string[] terms = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0)
                return 0;

            string key = UrlKey(url);
            string urlLower = url.ToLowerInvariant();
            string titleLower = title.ToLowerInvariant();

            int quality = 3;
            foreach (string raw in terms)
            {
                string term = raw.ToLowerInvariant();
                int tier;
                if (key.StartsWith(term, StringComparison.Ordinal))
                    tier = 3;
                else if (HasWordStart(titleLower, term) || HasWordStart(urlLower, term))
                    tier = 2;
                else if (titleLower.Contains(term, StringComparison.Ordinal) || urlLower.Contains(term, StringComparison.Ordinal))
                    tier = 1;
                else
                    return 0;
                quality = Math.Min(quality, tier);
            }
            return quality;
        }

        private static bool HasWordStart(string haystack, string term)
        {
            int from = 0;
            while (from <= haystack.Length - term.Length)
            {
                int i = haystack.IndexOf(term, from, StringComparison.Ordinal);
                if (i < 0)
                    return false;
                if (i == 0 || !char.IsLetterOrDigit(haystack[i - 1]))
                    return true;
                from = i + 1;
            }
            return false;
        }

        // ------------------------------------------------------ inline completion

        /// <summary>
        /// True when the new box content is the old content with a tail removed -
        /// Backspace/Delete, or removing the selected completion: inline completion
        /// must not re-add it. Replacing everything (select-all, then type) is not a
        /// deletion.
        /// </summary>
        public static bool IsDeletion(string previousText, string newText) =>
            newText.Length < previousText.Length
            && previousText.StartsWith(newText, StringComparison.Ordinal);

        /// <summary>
        /// Best inline completion for what the user typed, or null. Rules: typed
        /// text has no whitespace; it must be a prefix of the URL without scheme
        /// (or without scheme and "www."), or of the full URL when typed with a
        /// scheme; without a '/' typed the completion stops at the end of the host
        /// (and navigates to the site root); the highest score wins, ties go to the
        /// shorter completion; nothing is offered when it would add no text.
        /// </summary>
        public static InlineCompletion? ComputeInline(string typed, IEnumerable<(string Url, double Score)> candidates)
        {
            if (typed.Length == 0 || typed.Any(char.IsWhiteSpace))
                return null;

            Match scheme = SchemeRegex().Match(typed);
            int bodyStart = scheme.Success ? scheme.Length : 0;
            bool hasPath = typed.IndexOf('/', bodyStart) >= 0;

            InlineCompletion? best = null;
            double bestScore = double.MinValue;

            foreach ((string url, double score) in candidates)
            {
                if (!IsSuggestibleUrl(url))
                    continue;
                Match urlScheme = SchemeRegex().Match(url);
                if (!urlScheme.Success)
                    continue;
                string schemePart = urlScheme.Value;
                string rest = url[schemePart.Length..];

                // Each form is (text compared against typed, text to prepend to rebuild a URL).
                List<(string Form, string UrlPrefix)> forms = [];
                if (scheme.Success)
                    forms.Add((url, ""));
                else
                {
                    forms.Add((rest, schemePart));
                    if (rest.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                        forms.Add((rest[4..], schemePart + rest[..4]));
                }

                foreach ((string form, string urlPrefix) in forms)
                {
                    if (!form.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string text;
                    string target;
                    if (hasPath)
                    {
                        text = form.TrimEnd('/');
                        target = url;
                    }
                    else
                    {
                        int slash = form.IndexOf('/', bodyStart);
                        string hostForm = slash >= 0 ? form[..slash] : form;
                        text = hostForm;
                        target = slash >= 0 ? urlPrefix + hostForm + "/" : url;
                    }

                    if (text.Length <= typed.Length)
                        continue;

                    text = typed + text[typed.Length..];
                    if (score > bestScore || (score == bestScore && best != null && text.Length < best.Text.Length))
                    {
                        best = new InlineCompletion(text, target, typed.Length);
                        bestScore = score;
                    }
                    break; // first matching form is enough for this candidate
                }
            }
            return best;
        }

        // ----------------------------------------------------------- row assembly

        public static OmniboxResult Build(
            string typedText,
            OmniboxOptions options,
            IReadOnlyList<OpenTabCandidate> tabs,
            IReadOnlyList<BookmarkCandidate> bookmarks,
            IReadOnlyList<HistoryCandidate> history,
            IReadOnlyList<string> searchSuggestions,
            DateTime nowUtc,
            bool allowInline,
            int maxRows = OmniboxOptions.DefaultMaxRows)
        {
            string text = typedText.Trim();
            OmniboxInputKind kind = OmniboxInput.Classify(text);
            if (kind == OmniboxInputKind.Empty)
                return OmniboxResult.Empty;

            if (kind is OmniboxInputKind.InternalPage or OmniboxInputKind.FilePath)
                return new OmniboxResult([GoToRow(text, text)], null);

            // ---- local candidates, de-duplicated (tab > bookmark > history)
            var seen = new HashSet<string>();

            List<(OpenTabCandidate Tab, int Quality)> tabHits = options.OpenTabs
                ? [.. tabs.Where(t => IsSuggestibleUrl(t.Url))
                    .Select(t => (Tab: t, Quality: MatchQuality(text, t.Url, t.Title)))
                    .Where(x => x.Quality > 0)
                    .OrderByDescending(x => x.Quality)
                    .Where(x => seen.Add(UrlKey(x.Tab.Url)))]
                : [];

            List<(BookmarkCandidate Bookmark, int Quality)> bookmarkHits = options.Bookmarks
                ? [.. bookmarks.Where(b => IsSuggestibleUrl(b.Url))
                    .Select(b => (Bookmark: b, Quality: MatchQuality(text, b.Url, b.Title)))
                    .Where(x => x.Quality > 0)
                    .OrderByDescending(x => x.Quality)
                    .Where(x => seen.Add(UrlKey(x.Bookmark.Url)))]
                : [];

            List<(HistoryCandidate History, int Quality, double Frecency)> historyHits = options.History
                ? [.. history.Where(h => IsSuggestibleUrl(h.Address))
                    .Select(h => (History: h,
                        Quality: MatchQuality(text, h.Address, h.Title),
                        Frecency: Frecency(h.VisitCount, h.LastVisitedUtc, nowUtc)))
                    .Where(x => x.Quality > 0)
                    .OrderByDescending(x => x.Quality)
                    .ThenByDescending(x => x.Frecency)
                    .Where(x => seen.Add(UrlKey(x.History.Address)))]
                : [];

            // ---- inline completion (Top Hits): bookmarks and history only
            InlineCompletion? inline = null;
            if (options.TopHits && allowInline && (options.History || options.Bookmarks))
            {
                IEnumerable<(string Url, double Score)> inlineCandidates =
                    (options.Bookmarks ? bookmarks.Select(b => (b.Url, BookmarkInlineScore)) : [])
                    .Concat(options.History
                        ? history.Select(h => (h.Address, Frecency(h.VisitCount, h.LastVisitedUtc, nowUtc)))
                        : []);
                inline = ComputeInline(text, inlineCandidates);
            }

            // ---- default rows
            var rows = new List<OmniboxSuggestion>();
            string navigationUrl = OmniboxInput.ToNavigationUrl(text, options.SearchUrlTemplate);

            if (inline != null)
            {
                string title = FindTitle(inline.Url, bookmarks, history) ?? StripScheme(inline.Url);
                rows.Add(new OmniboxSuggestion
                {
                    Kind = OmniboxSuggestionKind.Navigate,
                    Title = title,
                    Detail = inline.Url,
                    Target = inline.Url,
                    FillText = inline.Text,
                    IsTopHit = true,
                });
                _ = seen.Add(UrlKey(inline.Url));
            }

            if (kind == OmniboxInputKind.Url && (inline == null || UrlKey(inline.Url) != UrlKey(navigationUrl)))
                rows.Add(GoToRow(text, navigationUrl));

            rows.Add(new OmniboxSuggestion
            {
                Kind = OmniboxSuggestionKind.Search,
                Title = $"Search {options.EngineName} for '{text}'",
                Target = text,
                FillText = text,
            });

            bool remoteAllowed = options.SearchEngineSuggestions && OmniboxInput.AllowsRemoteSuggestions(text);

            if (options.AskAssistant && options.EngineIsKagi && remoteAllowed && OmniboxInput.LooksLikeQuestion(text))
            {
                rows.Add(new OmniboxSuggestion
                {
                    Kind = OmniboxSuggestionKind.AskAssistant,
                    Title = $"Ask Kagi: '{text.TrimEnd('?')}'",
                    Target = text.TrimEnd('?') + "?",
                    FillText = text,
                });
            }

            // ---- local rows, leaving room for a few search suggestions
            List<string> suggestions = remoteAllowed
                ? [.. searchSuggestions.Where(s => !string.Equals(s, text, StringComparison.OrdinalIgnoreCase)).Take(MaxSuggestionRows)]
                : [];
            int localBudget = Math.Max(0, maxRows - rows.Count - Math.Min(suggestions.Count, 3));
            var local = new List<OmniboxSuggestion>();

            // Local rows exclude the inline row's URL (already shown as the top hit).
            string? inlineKey = inline == null ? null : UrlKey(inline.Url);

            local.AddRange(tabHits.Where(x => UrlKey(x.Tab.Url) != inlineKey).Take(MaxTabRows).Select(x => new OmniboxSuggestion
            {
                Kind = OmniboxSuggestionKind.SwitchToTab,
                Title = TitleOrUrl(x.Tab.Title, x.Tab.Url),
                Detail = x.Tab.Url,
                Target = x.Tab.Url,
                FillText = x.Tab.Url,
                Payload = x.Tab.Tab,
            }));
            local.AddRange(bookmarkHits.Where(x => UrlKey(x.Bookmark.Url) != inlineKey).Take(MaxBookmarkRows).Select(x => new OmniboxSuggestion
            {
                Kind = OmniboxSuggestionKind.Bookmark,
                Title = TitleOrUrl(x.Bookmark.Title, x.Bookmark.Url),
                Detail = x.Bookmark.Url,
                Target = x.Bookmark.Url,
                FillText = x.Bookmark.Url,
            }));
            local.AddRange(historyHits.Where(x => UrlKey(x.History.Address) != inlineKey).Take(MaxHistoryRows).Select(x => new OmniboxSuggestion
            {
                Kind = OmniboxSuggestionKind.History,
                Title = TitleOrUrl(x.History.Title, x.History.Address),
                Detail = x.History.Address,
                Target = x.History.Address,
                FillText = x.History.Address,
                HistoryEntryIds = x.History.EntryIds,
            }));
            rows.AddRange(local.Take(localBudget));

            foreach (string s in suggestions)
            {
                rows.Add(new OmniboxSuggestion
                {
                    Kind = OmniboxSuggestionKind.SearchSuggestion,
                    Title = s,
                    Target = s,
                    FillText = s,
                });
            }

            return new OmniboxResult([.. rows.Take(Math.Max(1, maxRows))], inline);
        }

        private static OmniboxSuggestion GoToRow(string text, string url) => new()
        {
            Kind = OmniboxSuggestionKind.Navigate,
            Title = $"Go to {text}",
            Detail = url,
            Target = url,
            FillText = text,
        };

        private static string TitleOrUrl(string title, string url) =>
            string.IsNullOrWhiteSpace(title) ? StripScheme(url) : title;

        private static string? FindTitle(string url, IReadOnlyList<BookmarkCandidate> bookmarks, IReadOnlyList<HistoryCandidate> history)
        {
            string key = UrlKey(url);
            string? title = bookmarks.FirstOrDefault(b => UrlKey(b.Url) == key)?.Title;
            title = string.IsNullOrWhiteSpace(title)
                ? history.FirstOrDefault(h => UrlKey(h.Address) == key && !string.IsNullOrWhiteSpace(h.Title))?.Title
                : title;
            return string.IsNullOrWhiteSpace(title) ? null : title;
        }
    }
}
