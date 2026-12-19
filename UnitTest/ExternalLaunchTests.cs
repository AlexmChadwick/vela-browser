using System.Collections.Generic;
using Xunit;

namespace Orion
{
    public class ExternalLaunchTests
    {
        [Fact]
        public void SwitchesAreSkipped() =>
            Assert.Empty(ExternalLaunch.UrlsFromArgs(["--profile=3", "--engine=blink"]));

        [Fact]
        public void HttpUrlsPassThrough() =>
            Assert.Equal(["https://example.com/a?b=c"],
                ExternalLaunch.UrlsFromArgs(["--profile=1", "https://example.com/a?b=c"]));

        [Fact]
        public void DriveLetterPath_BecomesFileUrl() =>
            Assert.Equal(["file:///C:/Users/me/My%20Docs/page%231.html"],
                ExternalLaunch.UrlsFromArgs([@"C:\Users\me\My Docs\page#1.html"]));

        [Fact]
        public void UncPath_BecomesFileUrlWithHost() =>
            Assert.Equal("file://server/share/a%20b.pdf", ExternalLaunch.FileUrlFromPath(@"\\server\share\a b.pdf"));

        [Fact]
        public void UnknownSchemesAndJunk_AreIgnored() =>
            Assert.Empty(ExternalLaunch.UrlsFromArgs(["javascript:alert(1)", "notaurl", ""]));

        [Fact]
        public void QuotedArgument_IsUnquoted() =>
            Assert.Equal(["https://example.com/"], ExternalLaunch.UrlsFromArgs(["\"https://example.com/\""]));
    }
}
