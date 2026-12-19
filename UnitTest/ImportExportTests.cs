using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Orion
{
    public class BookmarksHtmlTests
    {
        private static List<BookmarkHtmlNode> Sample()
        {
            BookmarkHtmlNode bar = BookmarkHtmlNode.Folder("Bookmarks bar", isToolbar: true, addDate: 1700000000);
            bar.Children.Add(BookmarkHtmlNode.Bookmark("Tom & \"Jerry\" <1>", "https://example.com/?a=1&b=2", 1700000001));
            BookmarkHtmlNode sub = BookmarkHtmlNode.Folder("Nested 'deep'");
            sub.Children.Add(BookmarkHtmlNode.Bookmark("Deep", "https://deep.example/"));
            bar.Children.Add(sub);
            return [bar, BookmarkHtmlNode.Bookmark("Root", "https://root.example/")];
        }

        [Fact]
        public void Write_HasNetscapeStructureAndEscaping()
        {
            string html = BookmarksHtml.Write(Sample());
            Assert.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>", html);
            Assert.Contains("PERSONAL_TOOLBAR_FOLDER=\"true\"", html);
            Assert.Contains("ADD_DATE=\"1700000001\"", html);
            Assert.Contains("HREF=\"https://example.com/?a=1&amp;b=2\"", html);
            Assert.Contains("Tom &amp; &quot;Jerry&quot; &lt;1&gt;", html);
            Assert.Contains("Nested &#39;deep&#39;", html);
            Assert.Equal(html.Split("<DL><p>").Length, html.Split("</DL><p>").Length);
        }

        [Fact]
        public void RoundTrip_PreservesTreeTitlesUrlsDatesAndToolbarFlag()
        {
            List<BookmarkHtmlNode> parsed = BookmarksHtml.Parse(BookmarksHtml.Write(Sample()));
            Assert.Equal(2, parsed.Count);
            BookmarkHtmlNode bar = parsed[0];
            Assert.True(bar.IsFolder && bar.IsToolbar);
            Assert.Equal("Bookmarks bar", bar.Title);
            Assert.Equal((long?)1700000000, bar.AddDate);
            Assert.Equal("Tom & \"Jerry\" <1>", bar.Children[0].Title);
            Assert.Equal("https://example.com/?a=1&b=2", bar.Children[0].Url);
            Assert.Equal((long?)1700000001, bar.Children[0].AddDate);
            Assert.Equal("Nested 'deep'", bar.Children[1].Title);
            Assert.Equal("https://deep.example/", bar.Children[1].Children[0].Url);
            Assert.False(parsed[1].IsFolder);
            Assert.Equal("https://root.example/", parsed[1].Url);
        }

        [Fact]
        public void Parse_ChromeStyleExport()
        {
            const string html = """
                <!DOCTYPE NETSCAPE-Bookmark-file-1>
                <!-- This is an automatically generated file. -->
                <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
                <TITLE>Bookmarks</TITLE>
                <H1>Bookmarks</H1>
                <DL><p>
                    <DT><H3 ADD_DATE="1600000000" LAST_MODIFIED="1600000001" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks bar</H3>
                    <DL><p>
                        <DT><A HREF="https://a.example/" ADD_DATE="1600000002" ICON="data:image/png;base64,AAAA">A</A>
                    </DL><p>
                    <DT><H3 ADD_DATE="1600000003">Other bookmarks</H3>
                    <DL><p>
                        <DT><A HREF="https://b.example/">B</A>
                    </DL><p>
                </DL><p>
                """;
            List<BookmarkHtmlNode> nodes = BookmarksHtml.Parse(html);
            Assert.Equal(2, nodes.Count);
            Assert.True(nodes[0].IsToolbar);
            Assert.Equal("A", nodes[0].Children[0].Title);
            Assert.Equal("Other bookmarks", nodes[1].Title);
            Assert.False(nodes[1].IsToolbar);
            Assert.Equal("https://b.example/", nodes[1].Children[0].Url);
        }

        [Fact]
        public void Parse_FirefoxStyle_SkipsPlaceQueriesAndSeparators()
        {
            const string html = """
                <!DOCTYPE NETSCAPE-Bookmark-file-1>
                <DL><p>
                <DT><H3 ADD_DATE="1500000000" LAST_MODIFIED="1500000001">Bookmarks Menu</H3>
                <DL><p>
                <DT><A HREF="place:type=6&sort=14" ADD_DATE="1">Recent Tags</A>
                <HR>
                <DT><A HREF="https://f.example/" ADD_DATE="1500000002" TAGS="x">Fox &amp; Co</A>
                <DD>A description line
                </DL><p>
                <DT><H3 ADD_DATE="1500000003" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks Toolbar</H3>
                <DL><p>
                </DL><p>
                </DL>
                """;
            List<BookmarkHtmlNode> nodes = BookmarksHtml.Parse(html);
            Assert.Equal(2, nodes.Count);
            Assert.Single(nodes[0].Children);
            Assert.Equal("Fox & Co", nodes[0].Children[0].Title);
            Assert.True(nodes[1].IsToolbar);
            Assert.Empty(nodes[1].Children);
        }

        [Fact]
        public void Parse_SafariStyle_ValuelessAttributesAndLowercaseTags()
        {
            const string html = "<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<dl><p><dt><h3 FOLDED ADD_DATE=\"5\">Favorites</h3>\n"
                + "<dl><p><dt><a href='https://s.example/x?y=1&amp;z=2'>Sa<b>f</b>ari\n  page</a></dl><p></dl>";
            List<BookmarkHtmlNode> nodes = BookmarksHtml.Parse(html);
            Assert.Single(nodes);
            Assert.Equal("Favorites", nodes[0].Title);
            BookmarkHtmlNode link = Assert.Single(nodes[0].Children);
            Assert.Equal("Safari page", link.Title);
            Assert.Equal("https://s.example/x?y=1&z=2", link.Url);
        }

        [Fact]
        public void Parse_MalformedInput_DoesNotThrowAndKeepsWhatItCan()
        {
            // Unclosed </A>, </H3>, extra </DL>, unterminated tag at the end, missing HREF.
            const string html = "<DL><DT><H3>Folder<DL><DT><A HREF=\"https://one.example/\">One<DT><A HREF=\"https://two.example/\">Two</A>"
                + "<DT><A>No href</A></DL></DL></DL><DT><A HREF=\"https://after.example/\">After</A><DT><A HREF=\"unterminated";
            List<BookmarkHtmlNode> nodes = BookmarksHtml.Parse(html);
            Assert.Equal(3, BookmarksHtml.CountBookmarks(nodes));
            Assert.Equal("Folder", nodes[0].Title);
            Assert.Equal(new[] { "One", "Two" }, nodes[0].Children.Select(c => c.Title));
            Assert.Equal("After", nodes[1].Title);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not html at all")]
        [InlineData("<<<>>><DL<")]
        public void Parse_Garbage_ReturnsEmpty(string input) => Assert.Empty(BookmarksHtml.Parse(input));

        [Fact]
        public void Parse_NormalisesMicrosecondDates()
        {
            List<BookmarkHtmlNode> nodes = BookmarksHtml.Parse(
                "<DL><DT><A HREF=\"https://d.example/\" ADD_DATE=\"1700000000000000\">D</A></DL>");
            Assert.Equal((long?)1700000000, nodes[0].AddDate);
        }

        [Fact]
        public void FromEntries_BuildsTreeAndFlagsBar()
        {
            var entries = new List<BookmarkEntry>
            {
                new() { Id = 1, Title = "Bar", IsFolder = true, FolderType = 1, ParentFolderId = 0 },
                new() { Id = 2, Title = "Sub", IsFolder = true, ParentFolderId = 1 },
                new() { Id = 10, Title = "In sub", Url = "https://x.example/", ParentFolderId = 2 },
                new() { Id = 11, Title = "Loose", Url = "https://y.example/", ParentFolderId = 0 },
            };
            List<BookmarkHtmlNode> tree = BookmarksHtml.FromEntries(entries);
            Assert.Equal(2, tree.Count);
            Assert.True(tree[0].IsToolbar);
            Assert.Equal("In sub", tree[0].Children[0].Children[0].Title);
            Assert.Equal(2, BookmarksHtml.CountBookmarks(tree));
        }
    }

    public class BookmarksImporterTests
    {
        private sealed class Store
        {
            public long Next = 100;
            public List<BookmarkEntry> Entries = [
                new() { Id = 1, Title = "Bookmarks Bar", IsFolder = true, FolderType = 1, IsInternal = true },
                new() { Id = 2, Title = "Favorites", IsFolder = true, FolderType = 2, IsInternal = true },
            ];

            public long Folder(string name, long parent)
            {
                long id = Next++;
                Entries.Add(new BookmarkEntry { Id = id, Title = name, IsFolder = true, ParentFolderId = parent });
                return id;
            }

            public long Bookmark(string title, string url, long parent)
            {
                long id = Next++;
                Entries.Add(new BookmarkEntry { Id = id, Title = title, Url = url, ParentFolderId = parent });
                return id;
            }

            public BookmarkImportResult Import(List<BookmarkHtmlNode> nodes) =>
                BookmarksImporter.Import(nodes, [.. Entries], Folder, Bookmark);
        }

        private const string File =
            "<DL><DT><H3 PERSONAL_TOOLBAR_FOLDER=\"true\">Toolbar</H3><DL>"
            + "<DT><A HREF=\"https://bar.example/\">Bar</A></DL>"
            + "<DT><H3>Other</H3><DL><DT><A HREF=\"https://o.example/\">O</A><DT><A HREF=\"https://o.example/\">O again</A></DL></DL>";

        [Fact]
        public void ToolbarMergesIntoBar_RestGoesUnderImported()
        {
            var store = new Store();
            BookmarkImportResult r = store.Import(BookmarksHtml.Parse(File));

            Assert.True(r.MergedIntoBar);
            Assert.Equal(2, r.BookmarksAdded);
            Assert.Equal(1, r.DuplicatesSkipped);  // duplicate URL inside the same folder
            Assert.Equal(2, r.FoldersAdded);       // Imported + Other
            Assert.Contains(store.Entries, e => !e.IsFolder && e.Url == "https://bar.example/" && e.ParentFolderId == 1);
            BookmarkEntry imported = store.Entries.Single(e => e.IsFolder && e.Title == "Imported");
            BookmarkEntry other = store.Entries.Single(e => e.IsFolder && e.Title == "Other");
            Assert.Equal(imported.Id, other.ParentFolderId);
        }

        [Fact]
        public void ImportingTwiceAddsNothing()
        {
            var store = new Store();
            store.Import(BookmarksHtml.Parse(File));
            int count = store.Entries.Count;
            BookmarkImportResult second = store.Import(BookmarksHtml.Parse(File));
            Assert.Equal(count, store.Entries.Count);
            Assert.Equal(0, second.BookmarksAdded);
            Assert.Equal(0, second.FoldersAdded);
            Assert.Equal(3, second.DuplicatesSkipped);
        }

        [Fact]
        public void NoBarInStore_ToolbarFolderGoesUnderImportedAsNormalFolder()
        {
            var store = new Store();
            store.Entries.RemoveAll(e => e.FolderType == 1);
            BookmarkImportResult r = store.Import(BookmarksHtml.Parse(File));
            Assert.False(r.MergedIntoBar);
            Assert.Contains(store.Entries, e => e.IsFolder && e.Title == "Toolbar");
        }

        [Fact]
        public void FailedCreation_IsCountedNotThrown()
        {
            var store = new Store();
            BookmarkImportResult r = BookmarksImporter.Import(
                BookmarksHtml.Parse("<DL><DT><A HREF=\"https://a.example/\">A</A></DL>"),
                [.. store.Entries], store.Folder, (t, u, p) => 0);
            Assert.Equal(1, r.Failed);
            Assert.Equal(0, r.BookmarksAdded);
        }
    }

    public class PasswordCsvTests
    {
        private static PasswordEntry Entry(string url, string user, string pw, string otp = "") =>
            new() { Url = url, Username = user, Password = pw, VerificationKey = otp };

        [Fact]
        public void Write_UsesChromeColumns()
        {
            string csv = PasswordCsv.Write([Entry("https://example.com/login", "bob", "pw")]);
            Assert.Equal("name,url,username,password,note\r\nexample.com,https://example.com/login,bob,pw,\r\n", csv);
        }

        [Fact]
        public void Write_QuotesSpecialCharactersAndRoundTrips()
        {
            var entries = new[]
            {
                Entry("https://a.example/", "us,er", "p\"w\"d"),
                Entry("https://b.example/", "multi\nline", " spaced "),
                Entry("https://c.example/", "=cmd", "-1+1"),
            };
            List<List<string>> rows = PasswordCsv.Parse(PasswordCsv.Write(entries));
            Assert.Equal(4, rows.Count);
            Assert.Equal(new[] { "name", "url", "username", "password", "note" }, rows[0]);
            Assert.Equal("us,er", rows[1][2]);
            Assert.Equal("p\"w\"d", rows[1][3]);
            Assert.Equal("multi\nline", rows[2][2]);
            Assert.Equal(" spaced ", rows[2][3]);
            Assert.Equal("=cmd", rows[3][2]);
            Assert.Equal("-1+1", rows[3][3]);
        }

        [Fact]
        public void Write_AddsOtpauthColumnOnlyWhenNeeded()
        {
            string csv = PasswordCsv.Write([Entry("https://a.example/", "u", "p", "JBSWY3DP")]);
            List<List<string>> rows = PasswordCsv.Parse(csv);
            Assert.Equal("otpauth", rows[0][5]);
            Assert.Contains("secret=JBSWY3DP", rows[1][5]);
        }

        [Fact]
        public void Write_NoEntries_IsHeaderOnly() =>
            Assert.Equal("name,url,username,password,note\r\n", PasswordCsv.Write([]));

        [Fact]
        public void Parse_HandlesBomLfAndBlankTrailingLines()
        {
            List<List<string>> rows = PasswordCsv.Parse("﻿a,b\n\"x\"\"y\",\n\n");
            Assert.Equal(2, rows.Count);
            Assert.Equal(new[] { "a", "b" }, rows[0]);
            Assert.Equal(new[] { "x\"y", "" }, rows[1]);
        }
    }
}
