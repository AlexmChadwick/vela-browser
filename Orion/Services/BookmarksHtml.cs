using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;

namespace Orion
{
    /// <summary>
    /// One node of a bookmarks HTML document: either a folder (with children) or a bookmark (with a URL).
    /// </summary>
    public sealed class BookmarkHtmlNode
    {
        public string Title { get; set; } = string.Empty;

        /// <summary>Null for folders.</summary>
        public string? Url { get; set; }

        public bool IsFolder { get; set; }

        /// <summary>Creation time in Unix seconds, when the source records it.</summary>
        public long? AddDate { get; set; }

        /// <summary>Folder carries <c>PERSONAL_TOOLBAR_FOLDER="true"</c> (the bookmarks bar).</summary>
        public bool IsToolbar { get; set; }

        public List<BookmarkHtmlNode> Children { get; } = [];

        public static BookmarkHtmlNode Folder(string title, bool isToolbar = false, long? addDate = null) =>
            new() { Title = title, IsFolder = true, IsToolbar = isToolbar, AddDate = addDate };

        public static BookmarkHtmlNode Bookmark(string title, string url, long? addDate = null) =>
            new() { Title = title, Url = url, AddDate = addDate };
    }

    /// <summary>
    /// Writer and tolerant parser for the Netscape bookmarks HTML format
    /// (<c>&lt;!DOCTYPE NETSCAPE-Bookmark-file-1&gt;</c>) that Chrome, Edge, Firefox and Safari export and import.
    /// These files are not well-formed XML (unclosed &lt;DT&gt;/&lt;p&gt;, valueless attributes), so the parser is a
    /// small hand-written tag scanner rather than an XML/HTML library.
    /// </summary>
    public static class BookmarksHtml
    {
        // ---------------------------------------------------------------- writer

        public static string Write(IReadOnlyList<BookmarkHtmlNode> roots)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n");
            sb.Append("<!-- This is an automatically generated file.\n");
            sb.Append("     It will be read and overwritten.\n");
            sb.Append("     DO NOT EDIT! -->\n");
            sb.Append("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n");
            sb.Append("<TITLE>Bookmarks</TITLE>\n");
            sb.Append("<H1>Bookmarks</H1>\n");
            sb.Append("<DL><p>\n");
            WriteChildren(sb, roots, 1);
            sb.Append("</DL><p>\n");
            return sb.ToString();
        }

        private static void WriteChildren(StringBuilder sb, IReadOnlyList<BookmarkHtmlNode> nodes, int depth)
        {
            string indent = new(' ', depth * 4);
            foreach (BookmarkHtmlNode node in nodes)
            {
                if (node.IsFolder)
                {
                    sb.Append(indent).Append("<DT><H3");
                    AppendDate(sb, node.AddDate);
                    if (node.IsToolbar)
                        sb.Append(" PERSONAL_TOOLBAR_FOLDER=\"true\"");
                    sb.Append('>').Append(Escape(node.Title)).Append("</H3>\n");
                    sb.Append(indent).Append("<DL><p>\n");
                    WriteChildren(sb, node.Children, depth + 1);
                    sb.Append(indent).Append("</DL><p>\n");
                }
                else
                {
                    sb.Append(indent).Append("<DT><A HREF=\"").Append(Escape(node.Url ?? string.Empty)).Append('"');
                    AppendDate(sb, node.AddDate);
                    sb.Append('>').Append(Escape(node.Title)).Append("</A>\n");
                }
            }
        }

        private static void AppendDate(StringBuilder sb, long? addDate)
        {
            if (addDate is long d && d > 0)
                sb.Append(" ADD_DATE=\"").Append(d.ToString(CultureInfo.InvariantCulture)).Append('"');
        }

        /// <summary>HTML-escapes text for element content and double-quoted attribute values.</summary>
        public static string Escape(string text)
        {
            var sb = new StringBuilder(text.Length + 8);
            foreach (char c in text)
            {
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&#39;"); break;
                    default:
                        sb.Append(char.IsControl(c) ? ' ' : c);
                        break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Builds an export tree from the flat folder + bookmark entry lists the core returns
        /// (folders and bookmarks reference their parent through <c>ParentFolderId</c>; 0 is the root).
        /// The Bookmarks Bar folder (<c>FolderType == 1</c>) is flagged as the toolbar folder.
        /// </summary>
        public static List<BookmarkHtmlNode> FromEntries(IReadOnlyList<BookmarkEntry> entries)
        {
            var byParent = new Dictionary<long, List<BookmarkEntry>>();
            foreach (BookmarkEntry e in entries)
            {
                if (!byParent.TryGetValue(e.ParentFolderId, out List<BookmarkEntry>? list))
                    byParent[e.ParentFolderId] = list = [];
                list.Add(e);
            }

            var visited = new HashSet<long>();
            var result = new List<BookmarkHtmlNode>();
            BuildLevel(result, 0, byParent, visited);
            return result;
        }

        private static void BuildLevel(
            List<BookmarkHtmlNode> target, long parentId,
            Dictionary<long, List<BookmarkEntry>> byParent, HashSet<long> visitedFolders)
        {
            if (!byParent.TryGetValue(parentId, out List<BookmarkEntry>? list))
                return;

            foreach (BookmarkEntry e in list)
            {
                if (e.IsFolder)
                {
                    if (!visitedFolders.Add(e.Id))
                        continue;  // corrupt data: folder cycle
                    BookmarkHtmlNode folder = BookmarkHtmlNode.Folder(e.Title, isToolbar: e.FolderType == 1);
                    BuildLevel(folder.Children, e.Id, byParent, visitedFolders);
                    target.Add(folder);
                }
                else
                {
                    target.Add(BookmarkHtmlNode.Bookmark(e.Title, e.Url));
                }
            }
        }

        public static int CountBookmarks(IReadOnlyList<BookmarkHtmlNode> nodes)
        {
            int count = 0;
            foreach (BookmarkHtmlNode n in nodes)
                count += n.IsFolder ? CountBookmarks(n.Children) : 1;
            return count;
        }

        // ---------------------------------------------------------------- parser

        /// <summary>
        /// Parses a bookmarks HTML document into a tree. Never throws on malformed input; unknown tags and
        /// text are ignored. Entries without an HREF and Firefox "place:" smart-bookmark queries are skipped.
        /// </summary>
        public static List<BookmarkHtmlNode> Parse(string html)
        {
            var root = new BookmarkHtmlNode { IsFolder = true };
            // Open <DL> levels; the top element is where new entries are added. A <DL> that does not follow an
            // <H3> (the outermost one) pushes the current container again so </DL> pops stay symmetrical.
            var stack = new List<BookmarkHtmlNode> { root };
            BookmarkHtmlNode? pendingFolder = null;

            int i = 0;
            int n = html.Length;
            while (i < n)
            {
                int lt = html.IndexOf('<', i);
                if (lt < 0)
                    break;

                if (string.CompareOrdinal(html, lt, "<!--", 0, 4) == 0)
                {
                    int commentEnd = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    i = commentEnd < 0 ? n : commentEnd + 3;
                    continue;
                }

                int gt = FindTagEnd(html, lt + 1);
                if (gt < 0)
                    break;
                string inner = html.Substring(lt + 1, gt - lt - 1);
                i = gt + 1;

                if (inner.Length == 0 || inner[0] == '!' || inner[0] == '?')
                    continue;

                bool closing = inner[0] == '/';
                int pos = closing ? 1 : 0;
                int nameStart = pos;
                while (pos < inner.Length && !char.IsWhiteSpace(inner[pos]) && inner[pos] != '/')
                    pos++;
                string name = inner.Substring(nameStart, pos - nameStart).ToUpperInvariant();

                if (closing)
                {
                    if (name == "DL")
                    {
                        if (stack.Count > 1)
                            stack.RemoveAt(stack.Count - 1);
                        pendingFolder = null;
                    }
                    continue;
                }

                switch (name)
                {
                    case "DT":
                        pendingFolder = null;
                        break;

                    case "DL":
                        stack.Add(pendingFolder ?? stack[^1]);
                        pendingFolder = null;
                        break;

                    case "H3":
                    {
                        Dictionary<string, string> attrs = ParseAttributes(inner, pos);
                        string title = ReadElementText(html, ref i, "</h3");
                        BookmarkHtmlNode folder = BookmarkHtmlNode.Folder(title);
                        folder.AddDate = ParseDate(attrs.GetValueOrDefault("ADD_DATE"));
                        folder.IsToolbar = string.Equals(
                            attrs.GetValueOrDefault("PERSONAL_TOOLBAR_FOLDER"), "true", StringComparison.OrdinalIgnoreCase);
                        stack[^1].Children.Add(folder);
                        pendingFolder = folder;
                        break;
                    }

                    case "A":
                    {
                        pendingFolder = null;
                        Dictionary<string, string> attrs = ParseAttributes(inner, pos);
                        string title = ReadElementText(html, ref i, "</a");
                        string? href = attrs.GetValueOrDefault("HREF")?.Trim();
                        if (string.IsNullOrEmpty(href)
                            || href.StartsWith("place:", StringComparison.OrdinalIgnoreCase))
                            break;
                        if (title.Length == 0)
                            title = href;
                        stack[^1].Children.Add(
                            BookmarkHtmlNode.Bookmark(title, href, ParseDate(attrs.GetValueOrDefault("ADD_DATE"))));
                        break;
                    }
                }
            }

            return root.Children;
        }

        /// <summary>Finds the '&gt;' ending a tag, ignoring '&gt;' inside quoted attribute values.</summary>
        private static int FindTagEnd(string s, int start)
        {
            char quote = '\0';
            for (int k = start; k < s.Length; k++)
            {
                char c = s[k];
                if (quote != '\0')
                {
                    if (c == quote)
                        quote = '\0';
                    continue;
                }
                if ((c == '"' || c == '\'') && k > start && s[k - 1] == '=')
                {
                    quote = c;
                    continue;
                }
                if (c == '>')
                    return k;
            }
            // Unbalanced quote: fall back to the first '>'.
            return s.IndexOf('>', start);
        }

        private static Dictionary<string, string> ParseAttributes(string s, int pos)
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (pos < s.Length)
            {
                while (pos < s.Length && (char.IsWhiteSpace(s[pos]) || s[pos] == '/'))
                    pos++;
                int nameStart = pos;
                while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '=' && s[pos] != '/')
                    pos++;
                if (pos == nameStart)
                {
                    pos++;
                    continue;
                }
                string attrName = s.Substring(nameStart, pos - nameStart);

                while (pos < s.Length && char.IsWhiteSpace(s[pos]))
                    pos++;

                string value = string.Empty;
                if (pos < s.Length && s[pos] == '=')
                {
                    pos++;
                    while (pos < s.Length && char.IsWhiteSpace(s[pos]))
                        pos++;
                    if (pos < s.Length && (s[pos] == '"' || s[pos] == '\''))
                    {
                        char q = s[pos++];
                        int valueStart = pos;
                        while (pos < s.Length && s[pos] != q)
                            pos++;
                        value = s.Substring(valueStart, pos - valueStart);
                        if (pos < s.Length)
                            pos++;  // closing quote
                    }
                    else
                    {
                        int valueStart = pos;
                        while (pos < s.Length && !char.IsWhiteSpace(s[pos]))
                            pos++;
                        value = s.Substring(valueStart, pos - valueStart);
                    }
                }
                attrs.TryAdd(attrName, WebUtility.HtmlDecode(value));
            }
            return attrs;
        }

        /// <summary>
        /// Reads the text of the element whose start tag was just consumed (<paramref name="i"/> points after
        /// it), up to its closing tag. A missing closing tag is tolerated: the text then ends at the next
        /// entry/list tag. Inner tags are stripped, entities decoded, whitespace collapsed.
        /// </summary>
        private static string ReadElementText(string html, ref int i, string closeTag)
        {
            int close = html.IndexOf(closeTag, i, StringComparison.OrdinalIgnoreCase);
            int end = close;
            foreach (string boundary in new[] { "<dt", "<dl", "</dl" })
            {
                int b = html.IndexOf(boundary, i, StringComparison.OrdinalIgnoreCase);
                if (b >= 0 && (end < 0 || b < end))
                    end = b;
            }

            int next;
            if (end < 0)
            {
                end = html.Length;
                next = html.Length;
            }
            else if (end == close)
            {
                int closeGt = html.IndexOf('>', close);
                next = closeGt < 0 ? html.Length : closeGt + 1;
            }
            else
            {
                next = end;
            }

            string raw = html.Substring(i, end - i);
            i = next;
            return CollapseWhitespace(WebUtility.HtmlDecode(StripTags(raw)));
        }

        private static string StripTags(string s)
        {
            if (s.IndexOf('<') < 0)
                return s;
            var sb = new StringBuilder(s.Length);
            bool inTag = false;
            foreach (char c in s)
            {
                if (c == '<')
                    inTag = true;
                else if (c == '>' && inTag)
                    inTag = false;
                else if (!inTag)
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static string CollapseWhitespace(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool pendingSpace = false;
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    pendingSpace = sb.Length > 0;
                    continue;
                }
                if (pendingSpace)
                {
                    sb.Append(' ');
                    pendingSpace = false;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>Parses an ADD_DATE value into Unix seconds (some exporters use milliseconds or microseconds).</summary>
        private static long? ParseDate(string? value)
        {
            if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long v) || v <= 0)
                return null;
            if (v > 100_000_000_000_000L)
                return v / 1_000_000;
            if (v > 100_000_000_000L)
                return v / 1000;
            return v;
        }
    }
}
