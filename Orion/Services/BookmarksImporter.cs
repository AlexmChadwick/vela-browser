using System;
using System.Collections.Generic;
using System.Linq;

namespace Orion
{
    public sealed record BookmarkImportResult(
        int BookmarksAdded, int FoldersAdded, int DuplicatesSkipped, int Failed, bool MergedIntoBar);

    /// <summary>
    /// Applies a parsed bookmarks HTML tree to the bookmark store.
    /// <para>
    /// Placement follows what browsers do on HTML import: the folder the file marks as the toolbar
    /// (<c>PERSONAL_TOOLBAR_FOLDER</c>) is merged into the existing Bookmarks Bar; everything else is recreated
    /// under an "Imported" folder at the top level. Folders merge with same-named folders already present in the
    /// same place, and bookmarks whose URL already exists in the same folder are skipped, so importing the same
    /// file twice adds nothing.
    /// </para>
    /// </summary>
    public static class BookmarksImporter
    {
        public const string ImportedFolderName = "Imported";

        private sealed class Child(long id, string title, string? url, bool isFolder)
        {
            public long Id { get; } = id;
            public string Title { get; } = title;
            public string? Url { get; } = url;
            public bool IsFolder { get; } = isFolder;
        }

        private sealed class Session
        {
            private readonly Dictionary<long, List<Child>> _children = [];
            private readonly Func<string, long, long> _createFolder;
            private readonly Func<string, string, long, long> _createBookmark;

            public int BookmarksAdded;
            public int FoldersAdded;
            public int Duplicates;
            public int Failed;

            public Session(
                IEnumerable<BookmarkEntry> existing,
                Func<string, long, long> createFolder,
                Func<string, string, long, long> createBookmark)
            {
                _createFolder = createFolder;
                _createBookmark = createBookmark;
                foreach (BookmarkEntry e in existing)
                    ChildrenOf(e.ParentFolderId).Add(new Child(e.Id, e.Title, e.IsFolder ? null : e.Url, e.IsFolder));
            }

            private List<Child> ChildrenOf(long parentId)
            {
                if (!_children.TryGetValue(parentId, out List<Child>? list))
                    _children[parentId] = list = [];
                return list;
            }

            /// <summary>Returns the id of the same-named folder under <paramref name="parentId"/>, creating it if needed (0 on failure).</summary>
            public long EnsureFolder(string title, long parentId)
            {
                List<Child> siblings = ChildrenOf(parentId);
                Child? found = siblings.FirstOrDefault(c =>
                    c.IsFolder && string.Equals(c.Title, title, StringComparison.OrdinalIgnoreCase));
                if (found != null)
                    return found.Id;

                long id = _createFolder(title, parentId);
                if (id == 0)
                    return 0;
                siblings.Add(new Child(id, title, null, true));
                FoldersAdded++;
                return id;
            }

            public void AddBookmark(string title, string url, long parentId)
            {
                List<Child> siblings = ChildrenOf(parentId);
                if (siblings.Any(c => !c.IsFolder && string.Equals(c.Url, url, StringComparison.Ordinal)))
                {
                    Duplicates++;
                    return;
                }

                long id = _createBookmark(title, url, parentId);
                if (id == 0)
                {
                    Failed++;
                    return;
                }
                siblings.Add(new Child(id, title, url, false));
                BookmarksAdded++;
            }

            public void Merge(IReadOnlyList<BookmarkHtmlNode> nodes, long parentId)
            {
                foreach (BookmarkHtmlNode node in nodes)
                {
                    if (node.IsFolder)
                    {
                        string title = string.IsNullOrWhiteSpace(node.Title) ? "Untitled" : node.Title;
                        long folderId = EnsureFolder(title, parentId);
                        if (folderId == 0)
                        {
                            Failed += 1 + BookmarksHtml.CountBookmarks(node.Children);
                            continue;
                        }
                        Merge(node.Children, folderId);
                    }
                    else if (!string.IsNullOrEmpty(node.Url))
                    {
                        string title = string.IsNullOrWhiteSpace(node.Title) ? node.Url : node.Title;
                        AddBookmark(title, node.Url, parentId);
                    }
                }
            }
        }

        /// <param name="nodes">Result of <see cref="BookmarksHtml.Parse"/>.</param>
        /// <param name="existing">All current folders and bookmarks (flat, as returned by the core).</param>
        /// <param name="createFolder">(name, parentFolderId) to new folder id, 0 on failure.</param>
        /// <param name="createBookmark">(title, url, parentFolderId) to new bookmark id, 0 on failure.</param>
        public static BookmarkImportResult Import(
            IReadOnlyList<BookmarkHtmlNode> nodes,
            IReadOnlyList<BookmarkEntry> existing,
            Func<string, long, long> createFolder,
            Func<string, string, long, long> createBookmark)
        {
            long barId = existing.FirstOrDefault(e => e.IsFolder && e.FolderType == 1)?.Id ?? 0;
            var session = new Session(existing, createFolder, createBookmark);

            var toolbarFolders = new List<BookmarkHtmlNode>();
            List<BookmarkHtmlNode> rest = barId != 0
                ? ExtractToolbar(nodes, toolbarFolders)
                : new List<BookmarkHtmlNode>(nodes);

            bool merged = false;
            foreach (BookmarkHtmlNode toolbar in toolbarFolders)
            {
                session.Merge(toolbar.Children, barId);
                merged = true;
            }

            if (rest.Count > 0)
            {
                long importedId = session.EnsureFolder(ImportedFolderName, 0);
                if (importedId == 0)
                    session.Failed += BookmarksHtml.CountBookmarks(rest);
                else
                    session.Merge(rest, importedId);
            }

            return new BookmarkImportResult(
                session.BookmarksAdded, session.FoldersAdded, session.Duplicates, session.Failed, merged);
        }

        /// <summary>
        /// Splits the tree into toolbar folders (collected) and the remainder. A folder that merely wraps a
        /// toolbar folder is kept in the remainder only if it still holds other entries.
        /// </summary>
        private static List<BookmarkHtmlNode> ExtractToolbar(
            IReadOnlyList<BookmarkHtmlNode> nodes, List<BookmarkHtmlNode> toolbarFolders)
        {
            var rest = new List<BookmarkHtmlNode>();
            foreach (BookmarkHtmlNode node in nodes)
            {
                if (node.IsFolder && node.IsToolbar)
                {
                    toolbarFolders.Add(node);
                }
                else if (node.IsFolder)
                {
                    int before = toolbarFolders.Count;
                    List<BookmarkHtmlNode> keptChildren = ExtractToolbar(node.Children, toolbarFolders);
                    if (toolbarFolders.Count == before)
                    {
                        rest.Add(node);
                    }
                    else if (keptChildren.Count > 0)
                    {
                        BookmarkHtmlNode copy = BookmarkHtmlNode.Folder(node.Title, false, node.AddDate);
                        copy.Children.AddRange(keptChildren);
                        rest.Add(copy);
                    }
                }
                else
                {
                    rest.Add(node);
                }
            }
            return rest;
        }
    }
}
