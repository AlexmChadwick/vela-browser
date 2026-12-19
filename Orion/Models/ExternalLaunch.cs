using System;
using System.Collections.Generic;
using System.Linq;

namespace Orion
{
    /// <summary>
    /// Turns the command line Windows hands a default browser (<c>"Vela.exe" "%1"</c>:
    /// a URL, or the path of a file the user opened with Vela) into URLs to open.
    /// </summary>
    public static class ExternalLaunch
    {
        private static readonly string[] s_openableSchemes = ["http", "https", "file", "ftp"];

        /// <summary>
        /// The URLs to open from <paramref name="args"/>: switches (<c>--profile=</c>,
        /// <c>--engine=</c>, ...) are skipped, http/https/ftp/file URLs pass through,
        /// and Windows file paths (drive-letter or UNC) become <c>file:///</c> URLs.
        /// Anything else is ignored rather than guessed at.
        /// </summary>
        public static List<string> UrlsFromArgs(IEnumerable<string> args)
        {
            var urls = new List<string>();
            foreach (string raw in args)
            {
                string arg = raw.Trim().Trim('"');
                if (arg.Length == 0 || arg.StartsWith("--", StringComparison.Ordinal))
                    continue;
                if (IsWindowsPath(arg))
                {
                    urls.Add(FileUrlFromPath(arg));
                    continue;
                }
                if (Uri.TryCreate(arg, UriKind.Absolute, out Uri? uri)
                    && s_openableSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase))
                {
                    urls.Add(arg);
                }
            }
            return urls;
        }

        private static bool IsWindowsPath(string s) =>
            (s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && (s[2] == '\\' || s[2] == '/'))
            || s.StartsWith(@"\\", StringComparison.Ordinal);

        /// <summary>
        /// A <c>file:///</c> URL for a Windows path (<c>C:\a b\c.html</c> becomes
        /// <c>file:///C:/a%20b/c.html</c>; UNC <c>\\host\share\x</c> becomes
        /// <c>file://host/share/x</c>). Built by hand so it behaves identically
        /// wherever the logic runs.
        /// </summary>
        public static string FileUrlFromPath(string path)
        {
            string normalized = path.Replace('\\', '/');
            bool unc = normalized.StartsWith("//", StringComparison.Ordinal);
            string[] segments = normalized.TrimStart('/').Split('/');
            IEnumerable<string> encoded = segments.Select((segment, index) =>
                // Keep the drive-letter colon ("C:") unescaped.
                index == 0 && !unc && segment.Length == 2 && segment[1] == ':'
                    ? segment
                    : Uri.EscapeDataString(segment));
            return (unc ? "file://" : "file:///") + string.Join("/", encoded);
        }
    }
}
