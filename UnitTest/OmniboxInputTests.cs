using System;
using Xunit;

namespace Orion
{
    public class OmniboxInputTests
    {
        [Theory]
        [InlineData("", OmniboxInputKind.Empty)]
        [InlineData("   ", OmniboxInputKind.Empty)]
        [InlineData("hello world", OmniboxInputKind.Search)]
        [InlineData("python tutorial", OmniboxInputKind.Search)]
        [InlineData("re:zero", OmniboxInputKind.Search)]
        [InlineData("example.com", OmniboxInputKind.Url)]
        [InlineData("kagi.com/search", OmniboxInputKind.Url)]
        [InlineData("https://a.b", OmniboxInputKind.Url)]
        [InlineData("192.168.1.1", OmniboxInputKind.Url)]
        [InlineData("localhost", OmniboxInputKind.Url)]
        [InlineData("localhost:3000", OmniboxInputKind.Url)]
        [InlineData("mailto:a@b.c", OmniboxInputKind.Url)]
        [InlineData("about:blank", OmniboxInputKind.InternalPage)]
        [InlineData("orion://settings", OmniboxInputKind.InternalPage)]
        [InlineData("javascript:alert(1)", OmniboxInputKind.InternalPage)]
        [InlineData("C:\\Users\\me\\a.html", OmniboxInputKind.FilePath)]
        [InlineData("\\\\server\\share\\a.txt", OmniboxInputKind.FilePath)]
        [InlineData("file:///c:/a.html", OmniboxInputKind.FilePath)]
        [InlineData("/etc/hosts", OmniboxInputKind.FilePath)]
        [InlineData("~/notes.txt", OmniboxInputKind.FilePath)]
        public void Classify(string input, OmniboxInputKind expected) =>
            Assert.Equal(expected, OmniboxInput.Classify(input));

        [Fact]
        public void Classify_Null_IsEmpty() => Assert.Equal(OmniboxInputKind.Empty, OmniboxInput.Classify(null));

        // The default action must agree with the existing URL fixup.
        [Theory]
        [InlineData("http://example.com")]
        [InlineData("https://kagi.com/stats")]
        [InlineData("about:blank")]
        [InlineData("orion://settings")]
        [InlineData("example.com")]
        [InlineData("kagi.com/search")]
        [InlineData("192.168.1.1")]
        [InlineData("hello world")]
        [InlineData("python tutorial")]
        public void ToNavigationUrl_MatchesNormalizeUrl(string input)
        {
            const string template = "https://www.google.com/search?q=%s";
            Assert.Equal(MainWindowViewModel.NormalizeUrl(input, template), OmniboxInput.ToNavigationUrl(input, template));
        }

        [Theory]
        [InlineData("localhost", "http://localhost")]
        [InlineData("localhost:3000", "http://localhost:3000")]
        [InlineData("localhost:3000/x?y=1", "http://localhost:3000/x?y=1")]
        [InlineData("192.168.1.1:8080", "http://192.168.1.1:8080")]
        [InlineData("example.com:8080/x", "https://example.com:8080/x")]
        [InlineData("  example.com  ", "https://example.com")]
        public void ToNavigationUrl_HostPortForms(string input, string expected) =>
            Assert.Equal(expected, OmniboxInput.ToNavigationUrl(input));

        [Fact]
        public void ToNavigationUrl_UnknownColonText_IsASearch()
        {
            const string template = "https://duckduckgo.com/?q=%s";
            Assert.Equal("https://duckduckgo.com/?q=re%3Azero", OmniboxInput.ToNavigationUrl("re:zero", template));
        }

        [Fact]
        public void ToSearchUrl_EscapesQuery() =>
            Assert.Equal("https://x/?q=a%20b%26c", OmniboxInput.ToSearchUrl("a b&c", "https://x/?q=%s"));

        [Theory]
        [InlineData("password=hunter2")]
        [InlineData("my token: abc123")]
        [InlineData("https://user:pw@host.com/")]
        [InlineData("user:pw@host")]
        [InlineData("4111 1111 1111 1111")]
        [InlineData("ghp_abcdefghijklmnop1234")]
        [InlineData("eyJhbGciOiJIUzI1NiJ9abcdef")]
        [InlineData("abcdefghijklmnopqrstuvwxyz0123456789")]
        [InlineData("-----BEGIN PRIVATE KEY-----")]
        public void LooksSensitive_True(string input) => Assert.True(OmniboxInput.LooksSensitive(input));

        [Theory]
        [InlineData("how to cook rice")]
        [InlineData("my password manager")]
        [InlineData("example.com")]
        [InlineData("2024 olympics")]
        [InlineData("")]
        public void LooksSensitive_False(string input) => Assert.False(OmniboxInput.LooksSensitive(input));

        [Theory]
        [InlineData("rust lang", true)]
        [InlineData("weather", true)]
        [InlineData("example.com", false)]
        [InlineData("https://example.com/a b", false)]
        [InlineData("C:\\temp\\x", false)]
        [InlineData("/etc/passwd", false)]
        [InlineData("about:blank", false)]
        [InlineData("orion://settings", false)]
        [InlineData("password=abc", false)]
        [InlineData("user:pw@host", false)]
        [InlineData("   ", false)]
        [InlineData("", false)]
        public void AllowsRemoteSuggestions(string input, bool expected) =>
            Assert.Equal(expected, OmniboxInput.AllowsRemoteSuggestions(input));

        [Fact]
        public void AllowsRemoteSuggestions_Null_IsFalse() => Assert.False(OmniboxInput.AllowsRemoteSuggestions(null));

        [Fact]
        public void AllowsRemoteSuggestions_TooLong_IsFalse() =>
            Assert.False(OmniboxInput.AllowsRemoteSuggestions(new string('a', 150) + " " + new string('b', 150)));

        [Theory]
        [InlineData("kagi", "https://www.kagi.com")]
        [InlineData("  kagi ", "https://www.kagi.com")]
        [InlineData("two words", null)]
        [InlineData("kagi.com", null)]
        [InlineData("a/b", null)]
        [InlineData("", null)]
        public void CtrlEnterUrl(string input, string? expected) =>
            Assert.Equal(expected, OmniboxInput.ToCtrlEnterUrl(input));

        [Theory]
        [InlineData("how do magnets work", true)]
        [InlineData("What is rust", true)]
        [InlineData("best pizza?", true)]
        [InlineData("?", false)]
        [InlineData("pizza near me", false)]
        [InlineData("how", false)]
        public void LooksLikeQuestion(string input, bool expected) =>
            Assert.Equal(expected, OmniboxInput.LooksLikeQuestion(input));
    }

    public class SearchSuggestParserTests
    {
        private static string[] P(string? json, int max = 10) => [.. SearchSuggestParser.Parse(json, max)];

        [Fact]
        public void OpenSearch_Basic() =>
            Assert.Equal(new[] { "a", "b" }, P("[\"q\",[\"a\",\"b\"]]"));

        [Fact]
        public void OpenSearch_WithExtraArrays() =>
            Assert.Equal(new[] { "a", "b" }, P(
                "[\"q\",[\"a\",\"b\"],[\"d1\",\"d2\"],[\"u1\",\"u2\"],{\"google:suggesttype\":[\"QUERY\",\"QUERY\"]}]"));

        [Fact]
        public void OpenSearch_BomAndWhitespace() =>
            Assert.Equal(new[] { "a" }, P("\uFEFF \n[\"q\",[\"a\"]]\n"));

        [Fact]
        public void TrailingCommaTolerated() =>
            Assert.Equal(new[] { "a" }, P("[\"q\",[\"a\",]]"));

        [Fact]
        public void NonStringItemsAreSkipped() =>
            Assert.Equal(new[] { "x", "y" }, P("[\"q\",[1,null,\"x\",{\"k\":1},[\"n\"],\"y\"]]"));

        [Fact]
        public void DuplicatesIgnoringCase_AndBlanksAndControlCharsDropped() =>
            Assert.Equal(new[] { "Rust", "go" }, P("[\"q\",[\"Rust\",\"rust\",\"  \",\"bad\\u0007\",\" go \"]]"));

        [Fact]
        public void MaxIsHonoured() =>
            Assert.Equal(new[] { "a", "b" }, P("[\"q\",[\"a\",\"b\",\"c\",\"d\"]]", max: 2));

        [Fact]
        public void OverlongSuggestionsDropped()
        {
            string json = "[\"q\",[\"" + new string('x', 500) + "\",\"ok\"]]";
            Assert.Equal(new[] { "ok" }, P(json));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not json")]
        [InlineData("{\"a\":1}")]
        [InlineData("[]")]
        [InlineData("[\"q\"]")]
        [InlineData("[\"q\",\"notarray\"]")]
        [InlineData("[\"q\",{\"a\":1}]")]
        [InlineData("[\"q\",[\"a\"")]
        [InlineData("[[[[[[[[[[[[\"deep\"]]]]]]]]]]]]")]
        [InlineData("window.baidu.sug({q:\"a\",s:[\"b\"]});")]
        [InlineData("\u0000\u0001")]
        public void MalformedInput_YieldsEmpty(string? json) => Assert.Empty(SearchSuggestParser.Parse(json));

        [Fact]
        public void OversizedResponse_YieldsEmpty() =>
            Assert.Empty(SearchSuggestParser.Parse("[\"q\",[\"a\"]]" + new string(' ', SearchSuggestParser.MaxResponseChars)));

        [Fact]
        public void BuildUrl_EscapesQuery() =>
            Assert.Equal("https://s.example/suggest?q=a%20b%26c%3Dd",
                SearchSuggestParser.BuildUrl("https://s.example/suggest?q=%s", "a b&c=d"));

        [Theory]
        [InlineData("https://kagi.com/suggest?q=%s", true)]
        [InlineData("HTTPS://kagi.com/suggest?q=%s", true)]
        [InlineData("http://suggestion.baidu.com/su?wd=%s", false)]
        [InlineData("https://no-placeholder.example/", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsAllowedTemplate(string? template, bool expected) =>
            Assert.Equal(expected, SearchSuggestParser.IsAllowedTemplate(template));

        [Fact]
        public void EveryEngineHasASuggestTemplateWithPlaceholder()
        {
            foreach (SearchEngine engine in SearchEngines.All)
                Assert.Contains("%s", SearchEngines.Get(engine).SuggestionUrlTemplate);
        }
    }
}
