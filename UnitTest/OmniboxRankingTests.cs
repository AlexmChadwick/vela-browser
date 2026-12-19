using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Orion
{
    public class OmniboxRankingTests
    {
        private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        private static readonly OmniboxOptions AllOn = new(
            TopHits: true,
            SearchEngineSuggestions: true,
            AskAssistant: true,
            History: true,
            Bookmarks: true,
            OpenTabs: true,
            EngineName: "Google",
            SearchUrlTemplate: "https://www.google.com/search?q=%s",
            SuggestUrlTemplate: "https://suggest.example/?q=%s",
            EngineIsKagi: false);

        private static HistoryCandidate Hist(string url, string title = "", int visits = 1, int daysAgo = 0, params long[] ids) =>
            new(url, title, visits, Now.AddDays(-daysAgo), ids);

        private static OmniboxResult Build(
            string text,
            OmniboxOptions? options = null,
            IReadOnlyList<OpenTabCandidate>? tabs = null,
            IReadOnlyList<BookmarkCandidate>? bookmarks = null,
            IReadOnlyList<HistoryCandidate>? history = null,
            IReadOnlyList<string>? suggestions = null,
            bool allowInline = true,
            int maxRows = 10) =>
            OmniboxRanking.Build(text, options ?? AllOn, tabs ?? [], bookmarks ?? [], history ?? [],
                suggestions ?? [], Now, allowInline, maxRows);

        // ------------------------------------------------------------ frecency

        [Fact]
        public void Frecency_NoVisits_IsZero() => Assert.Equal(0, OmniboxRanking.Frecency(0, Now, Now));

        [Fact]
        public void Frecency_RecentBeatsOld() =>
            Assert.True(OmniboxRanking.Frecency(1, Now.AddDays(-1), Now) > OmniboxRanking.Frecency(1, Now.AddDays(-200), Now));

        [Fact]
        public void Frecency_MoreVisitsBeatFewer() =>
            Assert.True(OmniboxRanking.Frecency(10, Now.AddDays(-2), Now) > OmniboxRanking.Frecency(2, Now.AddDays(-2), Now));

        [Fact]
        public void Frecency_ManyOldVisitsCanBeatOneRecent() =>
            Assert.True(OmniboxRanking.Frecency(100, Now.AddDays(-40), Now) > OmniboxRanking.Frecency(1, Now.AddDays(-1), Now));

        [Fact]
        public void Frecency_TypedBonus() =>
            Assert.True(OmniboxRanking.Frecency(3, Now, Now, typedCount: 2) > OmniboxRanking.Frecency(3, Now, Now));

        [Fact]
        public void Frecency_FutureVisitTreatedAsNow() =>
            Assert.Equal(OmniboxRanking.Frecency(1, Now, Now), OmniboxRanking.Frecency(1, Now.AddDays(3), Now));

        // ------------------------------------------------------- keys / matching

        [Theory]
        [InlineData("https://www.Example.com/", "http://example.com")]
        [InlineData("https://example.com/a/#frag", "https://example.com/a")]
        public void UrlKey_EqualForSamePage(string a, string b) =>
            Assert.Equal(OmniboxRanking.UrlKey(a), OmniboxRanking.UrlKey(b));

        [Fact]
        public void UrlKey_DifferentPaths_Differ() =>
            Assert.NotEqual(OmniboxRanking.UrlKey("https://example.com/a"), OmniboxRanking.UrlKey("https://example.com/b"));

        [Theory]
        [InlineData("about:blank", false)]
        [InlineData("data:text/html,hi", false)]
        [InlineData("javascript:void(0)", false)]
        [InlineData("orion://newtab", false)]
        [InlineData("", false)]
        [InlineData("https://example.com", true)]
        [InlineData("orion://settings", true)]
        public void IsSuggestibleUrl(string url, bool expected) =>
            Assert.Equal(expected, OmniboxRanking.IsSuggestibleUrl(url));

        [Fact]
        public void MatchQuality_Tiers()
        {
            Assert.Equal(3, OmniboxRanking.MatchQuality("goo", "https://www.google.com/", ""));
            Assert.Equal(2, OmniboxRanking.MatchQuality("docs", "https://example.com/x", "Kagi Docs"));
            Assert.Equal(1, OmniboxRanking.MatchQuality("ocs", "https://example.com/x", "Kagi Docs"));
            Assert.Equal(0, OmniboxRanking.MatchQuality("zzz", "https://example.com/x", "Kagi Docs"));
        }

        [Fact]
        public void MatchQuality_AllTermsMustMatch_WeakestWins()
        {
            Assert.Equal(0, OmniboxRanking.MatchQuality("kagi nope", "https://kagi.com", "Kagi"));
            Assert.Equal(2, OmniboxRanking.MatchQuality("kagi search", "https://kagi.com", "Kagi Search"));
        }

        [Fact]
        public void MatchQuality_CaseInsensitive() =>
            Assert.Equal(3, OmniboxRanking.MatchQuality("GOO", "https://Google.com", ""));

        // ----------------------------------------------------------- deletion

        [Theory]
        [InlineData("google.com", "goo")]   // removed the selected completion
        [InlineData("goo", "go")]           // Backspace
        public void IsDeletion_TailRemoved(string previous, string now) =>
            Assert.True(OmniboxRanking.IsDeletion(previous, now));

        [Fact]
        public void IsDeletion_ReplaceAll_IsNot() => Assert.False(OmniboxRanking.IsDeletion("https://x.com/", "g"));

        [Fact]
        public void IsDeletion_Growth_IsNot() => Assert.False(OmniboxRanking.IsDeletion("go", "goo"));

        [Fact]
        public void IsDeletion_Same_IsNot() => Assert.False(OmniboxRanking.IsDeletion("go", "go"));

        // ------------------------------------------------------- inline completion

        private static readonly (string Url, double Score)[] InlineCandidates =
        [
            ("https://www.google.com/search?q=x", 100),
            ("https://github.com/", 50),
        ];

        [Fact]
        public void Inline_CompletesHostWithoutSchemeAndWww()
        {
            InlineCompletion? c = OmniboxRanking.ComputeInline("goo", InlineCandidates);
            Assert.NotNull(c);
            Assert.Equal("google.com", c.Text);
            Assert.Equal("https://www.google.com/", c.Url);
            Assert.Equal(3, c.CompletionStart);
            Assert.Equal(7, c.CompletionLength);
        }

        [Fact]
        public void Inline_BestScoreWins()
        {
            Assert.Equal("google.com", OmniboxRanking.ComputeInline("g", InlineCandidates)?.Text);
            Assert.Equal("github.com", OmniboxRanking.ComputeInline("gi", InlineCandidates)?.Text);
        }

        [Fact]
        public void Inline_KeepsTypedCasing() =>
            Assert.Equal("GOOgle.com", OmniboxRanking.ComputeInline("GOO", InlineCandidates)?.Text);

        [Fact]
        public void Inline_NothingToAdd_IsNull() =>
            Assert.Null(OmniboxRanking.ComputeInline("github.com", InlineCandidates));

        [Fact]
        public void Inline_WithPath_CompletesFullPath()
        {
            InlineCompletion? c = OmniboxRanking.ComputeInline("google.com/s", InlineCandidates);
            Assert.NotNull(c);
            Assert.Equal("google.com/search?q=x", c.Text);
            Assert.Equal("https://www.google.com/search?q=x", c.Url);
        }

        [Fact]
        public void Inline_TypedScheme_MatchesFullUrl()
        {
            InlineCompletion? c = OmniboxRanking.ComputeInline("https://git", InlineCandidates);
            Assert.NotNull(c);
            Assert.Equal("https://github.com", c.Text);
            Assert.Equal("https://github.com/", c.Url);
        }

        [Fact]
        public void Inline_TypedWww_Matches()
        {
            InlineCompletion? c = OmniboxRanking.ComputeInline("www.goo", InlineCandidates);
            Assert.NotNull(c);
            Assert.Equal("www.google.com", c.Text);
        }

        [Theory]
        [InlineData("")]
        [InlineData("xyz")]
        [InlineData("goo gle")]
        [InlineData("oogle")]          // only prefixes, never mid-host
        public void Inline_NoMatch_IsNull(string typed) =>
            Assert.Null(OmniboxRanking.ComputeInline(typed, InlineCandidates));

        [Fact]
        public void Inline_IgnoresInternalPages() =>
            Assert.Null(OmniboxRanking.ComputeInline("ab", [("about:blank", 999)]));

        [Fact]
        public void Inline_TieGoesToShorterCompletion()
        {
            (string, double)[] candidates = [("https://examples.net/", 10), ("https://example.com/", 10)];
            Assert.Equal("example.com", OmniboxRanking.ComputeInline("exa", candidates)?.Text);
        }

        // -------------------------------------------------------------- Build rows

        [Fact]
        public void Build_Empty_NoRows() => Assert.Empty(Build("   ").Rows);

        [Fact]
        public void Build_PlainText_HasSearchRowFirst()
        {
            OmniboxResult r = Build("hello world");
            OmniboxSuggestion row = Assert.Single(r.Rows);
            Assert.Equal(OmniboxSuggestionKind.Search, row.Kind);
            Assert.Equal("Search Google for 'hello world'", row.Title);
            Assert.Equal("hello world", row.Target);
            Assert.Null(r.Inline);
        }

        [Fact]
        public void Build_UrlText_HasGoToThenSearch()
        {
            OmniboxResult r = Build("example.com");
            Assert.Equal(new[] { OmniboxSuggestionKind.Navigate, OmniboxSuggestionKind.Search }, r.Rows.Select(x => x.Kind).ToArray());
            Assert.Equal("https://example.com", r.Rows[0].Target);
            Assert.Equal("Go to example.com", r.Rows[0].Title);
        }

        [Theory]
        [InlineData("about:blank")]
        [InlineData("C:\\temp\\a.html")]
        public void Build_InternalOrFile_OnlyGoTo(string text)
        {
            OmniboxSuggestion row = Assert.Single(Build(text, suggestions: ["zzz"]).Rows);
            Assert.Equal(OmniboxSuggestionKind.Navigate, row.Kind);
            Assert.Equal(text, row.Target);
        }

        [Fact]
        public void Build_TabBeatsBookmarkBeatsHistory_Deduplicated()
        {
            OmniboxResult r = Build("exam",
                tabs: [new OpenTabCandidate("Example", "https://example.com/", "tab1")],
                bookmarks: [new BookmarkCandidate("Example", "https://www.example.com")],
                history: [Hist("http://example.com", "Example")],
                allowInline: false);
            OmniboxSuggestion row = Assert.Single(r.Rows, x => x.Kind != OmniboxSuggestionKind.Search);
            Assert.Equal(OmniboxSuggestionKind.SwitchToTab, row.Kind);
            Assert.Equal("tab1", row.Payload);
        }

        [Fact]
        public void Build_BookmarkBeatsHistory()
        {
            OmniboxResult r = Build("exam",
                bookmarks: [new BookmarkCandidate("Example", "https://example.com/")],
                history: [Hist("https://example.com/", "Example")],
                allowInline: false);
            Assert.Contains(r.Rows, x => x.Kind == OmniboxSuggestionKind.Bookmark);
            Assert.DoesNotContain(r.Rows, x => x.Kind == OmniboxSuggestionKind.History);
        }

        [Fact]
        public void Build_History_RankedByFrecency_WithinSameMatchQuality()
        {
            OmniboxResult r = Build("site",
                history:
                [
                    Hist("https://site-old.example/", "", visits: 1, daysAgo: 200),
                    Hist("https://site-busy.example/", "", visits: 30, daysAgo: 1),
                    Hist("https://site-once.example/", "", visits: 1, daysAgo: 1),
                ],
                allowInline: false);
            string[] order = [.. r.Rows.Where(x => x.Kind == OmniboxSuggestionKind.History).Select(x => x.Target)];
            Assert.Equal(new[] { "https://site-busy.example/", "https://site-once.example/", "https://site-old.example/" }, order);
        }

        [Fact]
        public void Build_HistoryRow_CarriesEntryIds_AndIsDeletable()
        {
            OmniboxResult r = Build("exam", history: [Hist("https://example.com/", "Example", 3, 0, 4, 5, 6)], allowInline: false);
            OmniboxSuggestion row = Assert.Single(r.Rows, x => x.Kind == OmniboxSuggestionKind.History);
            Assert.Equal(new[] { 4L, 5L, 6L }, row.HistoryEntryIds.ToArray());
            Assert.True(row.CanDelete);
        }

        [Fact]
        public void Build_NonHistoryRows_AreNotDeletable()
        {
            OmniboxResult r = Build("exam", bookmarks: [new BookmarkCandidate("Example", "https://example.com/")], allowInline: false);
            Assert.All(r.Rows, x => Assert.False(x.CanDelete));
        }

        [Fact]
        public void Build_InternalHistoryEntriesNeverSuggested()
        {
            OmniboxResult r = Build("blank", history: [Hist("about:blank", "blank page")], allowInline: false);
            Assert.DoesNotContain(r.Rows, x => x.Kind == OmniboxSuggestionKind.History);
        }

        [Fact]
        public void Build_SearchSuggestions_AppendedAndDeduplicatedAgainstTypedText()
        {
            OmniboxResult r = Build("hello", suggestions: ["hello", "Hello world", "hello kitty"]);
            Assert.Equal(2, r.Rows.Count(x => x.Kind == OmniboxSuggestionKind.SearchSuggestion));
            Assert.DoesNotContain(r.Rows, x => x.Kind == OmniboxSuggestionKind.SearchSuggestion && x.Title == "hello");
            Assert.Equal(OmniboxSuggestionKind.Search, r.Rows[0].Kind);
        }

        [Theory]
        [InlineData("example.com")]
        [InlineData("password=abc123")]
        [InlineData("user:pw@host")]
        public void Build_NoSuggestionRows_ForUrlOrSensitiveText(string text) =>
            Assert.DoesNotContain(Build(text, suggestions: ["a", "b"]).Rows, x => x.Kind == OmniboxSuggestionKind.SearchSuggestion);

        // ---------------------------------------------------------- settings

        [Fact]
        public void Settings_SearchEngineOff_NoSuggestionRows() =>
            Assert.DoesNotContain(
                Build("hello", AllOn with { SearchEngineSuggestions = false }, suggestions: ["hello world"]).Rows,
                x => x.Kind == OmniboxSuggestionKind.SearchSuggestion);

        [Fact]
        public void Settings_OpenTabsOff_NoTabRows() =>
            Assert.DoesNotContain(
                Build("exam", AllOn with { OpenTabs = false }, tabs: [new OpenTabCandidate("Example", "https://example.com/", "t")]).Rows,
                x => x.Kind == OmniboxSuggestionKind.SwitchToTab);

        [Fact]
        public void Settings_BookmarksOff_NoBookmarkRows_AndNoBookmarkInline()
        {
            OmniboxResult r = Build("exam", AllOn with { Bookmarks = false },
                bookmarks: [new BookmarkCandidate("Example", "https://example.com/")]);
            Assert.DoesNotContain(r.Rows, x => x.Kind == OmniboxSuggestionKind.Bookmark);
            Assert.Null(r.Inline);
        }

        [Fact]
        public void Settings_HistoryOff_NoHistoryRows_AndNoHistoryInline()
        {
            OmniboxResult r = Build("exam", AllOn with { History = false }, history: [Hist("https://example.com/", "Example", 9)]);
            Assert.DoesNotContain(r.Rows, x => x.Kind == OmniboxSuggestionKind.History);
            Assert.Null(r.Inline);
        }

        [Fact]
        public void Settings_TopHitsOff_NoInline_ButRowsRemain()
        {
            OmniboxResult r = Build("exam", AllOn with { TopHits = false }, history: [Hist("https://example.com/", "Example", 9)]);
            Assert.Null(r.Inline);
            Assert.Contains(r.Rows, x => x.Kind == OmniboxSuggestionKind.History);
            Assert.DoesNotContain(r.Rows, x => x.IsTopHit);
        }

        [Fact]
        public void Settings_EngineNameAndTemplate_AreUsed()
        {
            OmniboxResult r = Build("cats", AllOn with { EngineName = "DuckDuckGo" });
            Assert.Equal("Search DuckDuckGo for 'cats'", r.Rows[0].Title);
        }

        // ------------------------------------------------------------- inline in Build

        [Fact]
        public void Build_InlineCompletion_TopHitRowFirst()
        {
            OmniboxResult r = Build("goo", history: [Hist("https://www.google.com/", "Google", 5)]);
            Assert.NotNull(r.Inline);
            Assert.Equal("google.com", r.Inline.Text);
            OmniboxSuggestion top = r.Rows[0];
            Assert.True(top.IsTopHit);
            Assert.Equal(OmniboxSuggestionKind.Navigate, top.Kind);
            Assert.Equal("https://www.google.com/", top.Target);
            Assert.Equal("Google", top.Title);
            Assert.Equal("google.com", top.FillText);
            Assert.Contains(r.Rows, x => x.Kind == OmniboxSuggestionKind.Search);
            // the same page is not repeated as a history row
            Assert.DoesNotContain(r.Rows, x => x.Kind == OmniboxSuggestionKind.History);
        }

        [Fact]
        public void Build_InlineNotAllowed_NoInline() =>
            Assert.Null(Build("goo", history: [Hist("https://www.google.com/", "Google", 5)], allowInline: false).Inline);

        [Fact]
        public void Build_InlineFromBookmark()
        {
            OmniboxResult r = Build("kag", bookmarks: [new BookmarkCandidate("Kagi", "https://kagi.com/")]);
            Assert.Equal("kagi.com", r.Inline?.Text);
        }

        [Fact]
        public void Build_InlinePrefersBookmarkOverRarelyVisitedHistory()
        {
            OmniboxResult r = Build("ex",
                bookmarks: [new BookmarkCandidate("Ex Bookmark", "https://ex-bookmark.example/")],
                history: [Hist("https://ex-history.example/", "", 1, 100)]);
            Assert.Equal("ex-bookmark.example", r.Inline?.Text);
        }

        // ---------------------------------------------------------------- Ask Kagi

        [Fact]
        public void AskKagi_OnlyForKagiQuestions_WhenEnabled()
        {
            OmniboxOptions kagi = AllOn with { EngineName = "Kagi", EngineIsKagi = true };
            OmniboxSuggestion ask = Assert.Single(Build("how do magnets work", kagi).Rows, x => x.Kind == OmniboxSuggestionKind.AskAssistant);
            Assert.Equal("how do magnets work?", ask.Target);

            Assert.DoesNotContain(Build("how do magnets work", AllOn).Rows, x => x.Kind == OmniboxSuggestionKind.AskAssistant);
            Assert.DoesNotContain(Build("how do magnets work", kagi with { AskAssistant = false }).Rows, x => x.Kind == OmniboxSuggestionKind.AskAssistant);
            Assert.DoesNotContain(Build("how do magnets work", kagi with { SearchEngineSuggestions = false }).Rows, x => x.Kind == OmniboxSuggestionKind.AskAssistant);
            Assert.DoesNotContain(Build("pizza near me", kagi).Rows, x => x.Kind == OmniboxSuggestionKind.AskAssistant);
        }

        // ------------------------------------------------------------------ caps

        [Fact]
        public void Build_RowCountIsCapped()
        {
            var history = Enumerable.Range(0, 20).Select(i => Hist($"https://site{i}.example/", "", 1 + i)).ToList();
            var bookmarks = Enumerable.Range(0, 20).Select(i => new BookmarkCandidate($"site b{i}", $"https://b{i}.example/")).ToList();
            var tabs = Enumerable.Range(0, 20).Select(i => new OpenTabCandidate($"site t{i}", $"https://t{i}.example/", i)).ToList();
            var suggestions = Enumerable.Range(0, 20).Select(i => $"site suggestion {i}").ToList();

            OmniboxResult r = Build("site", tabs: tabs, bookmarks: bookmarks, history: history, suggestions: suggestions, allowInline: false);
            Assert.True(r.Rows.Count <= OmniboxOptions.DefaultMaxRows);
            Assert.Equal(OmniboxSuggestionKind.Search, r.Rows[0].Kind);
            // room is kept for search suggestions even when local sources are full
            Assert.Contains(r.Rows, x => x.Kind == OmniboxSuggestionKind.SearchSuggestion);

            Assert.True(Build("site", tabs: tabs, bookmarks: bookmarks, history: history, suggestions: suggestions, allowInline: false, maxRows: 4).Rows.Count <= 4);
        }

        [Fact]
        public void ParseEntryIds_SkipsGarbage()
        {
            Assert.Equal(new[] { 1L, 2L, 3L }, HistoryCandidate.ParseEntryIds("1,2,x,,3").ToArray());
            Assert.Empty(HistoryCandidate.ParseEntryIds(null));
            Assert.Empty(HistoryCandidate.ParseEntryIds(""));
        }
    }
}
