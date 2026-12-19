using Xunit;

namespace Orion
{
    public class MarkdownLinkTests
    {
        [Fact]
        public void Plain_TitleAndUrl() =>
            Assert.Equal("[Example](https://example.com/)", MarkdownLink.Format("Example", "https://example.com/"));

        [Fact]
        public void Brackets_AndBackslashes_AreEscaped() =>
            Assert.Equal(@"[a \[b\] c\\d](https://x.test/)", MarkdownLink.Format(@"a [b] c\d", "https://x.test/"));

        [Fact]
        public void EmptyTitle_FallsBackToUrl() =>
            Assert.Equal("[https://x.test/](https://x.test/)", MarkdownLink.Format("  ", "https://x.test/"));

        [Fact]
        public void LineBreaksInTitle_BecomeOneSpace() =>
            Assert.Equal("[one two](https://x.test/)", MarkdownLink.Format("one\r\n\ttwo", "https://x.test/"));

        [Fact]
        public void ParenthesesAndSpacesInUrl_ArePercentEncoded() =>
            Assert.Equal("[W](https://en.wikipedia.org/wiki/Foo_%28bar%29%20baz)",
                MarkdownLink.Format("W", "https://en.wikipedia.org/wiki/Foo_(bar) baz"));
    }
}
