using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Orion
{
    public enum OmniboxInputKind
    {
        Empty,
        /// <summary>Plain text: a search query.</summary>
        Search,
        /// <summary>Looks like a web address.</summary>
        Url,
        /// <summary>about:, orion:, javascript:, data: ... - never leaves the machine.</summary>
        InternalPage,
        /// <summary>file: URL, drive path, UNC path, ~/ ./ ../ or /path.</summary>
        FilePath,
    }

    /// <summary>
    /// Classifies address-bar text and turns it into a navigation URL. The URL
    /// fixup mirrors MainWindowViewModel.NormalizeUrl (absolute URI as is;
    /// no-space text containing '.' gets https://; everything else is a search),
    /// plus: host:port forms (localhost:3000), bare "localhost", and unknown
    /// "word:word" text is no longer mistaken for a URI scheme.
    /// </summary>
    public static partial class OmniboxInput
    {
        private static readonly string[] KnownSingleColonSchemes =
            ["about", "mailto", "tel", "data", "javascript", "view-source", "blob", "file", "sms"];

        [GeneratedRegex(@"^(about|orion|vela|chrome|edge|view-source|javascript|data|blob):(?!\s)", RegexOptions.IgnoreCase)]
        private static partial Regex InternalSchemeRegex();

        [GeneratedRegex(@"^(file:|[A-Za-z]:[\\/]|\\\\|~[\\/]|\.{1,2}[\\/]|/)", RegexOptions.IgnoreCase)]
        private static partial Regex FilePathRegex();

        [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*://")]
        private static partial Regex SchemeSlashesRegex();

        [GeneratedRegex(@"^(localhost|(\d{1,3}\.){3}\d{1,3}|[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+):\d{1,5}([/?#].*)?$", RegexOptions.IgnoreCase)]
        private static partial Regex HostPortRegex();

        [GeneratedRegex(@"^(localhost|(\d{1,3}\.){3}\d{1,3})(:\d{1,5})?([/?#].*)?$", RegexOptions.IgnoreCase)]
        private static partial Regex LocalHostRegex();

        [GeneratedRegex(@"^(localhost(:\d{1,5})?|(\d{1,3}\.){3}\d{1,3}:\d{1,5})([/?#].*)?$", RegexOptions.IgnoreCase)]
        private static partial Regex HttpLocalRegex();

        [GeneratedRegex(@"^://[^/\s?#]*@|^[^\s/:@]+:[^\s/@]+@\S", RegexOptions.None)]
        private static partial Regex UserInfoRegex();

        [GeneratedRegex(@"\b(pass(word|wd)?|pwd|passcode|secret|token|api[_\-]?key|apikey|auth|bearer|credential)s?\b\s*[:=]\s*\S", RegexOptions.IgnoreCase)]
        private static partial Regex SecretAssignmentRegex();

        [GeneratedRegex(@"^(sk|pk|rk|ghp|gho|ghs|ghu|github_pat|glpat|xox[abprs]|AKIA|ASIA|eyJ)[\-_A-Za-z0-9.]{12,}$")]
        private static partial Regex TokenPrefixRegex();

        [GeneratedRegex(@"^[A-Za-z0-9_\-+/=]{32,}$")]
        private static partial Regex LongOpaqueRegex();

        public static OmniboxInputKind Classify(string? text)
        {
            string t = text?.Trim() ?? "";
            if (t.Length == 0)
                return OmniboxInputKind.Empty;
            if (InternalSchemeRegex().IsMatch(t))
                return OmniboxInputKind.InternalPage;
            if (FilePathRegex().IsMatch(t))
                return OmniboxInputKind.FilePath;
            // Anything typed as scheme://... is an address even if it contains spaces.
            if (SchemeSlashesRegex().IsMatch(t))
                return OmniboxInputKind.Url;
            return IsUrlLike(t) ? OmniboxInputKind.Url : OmniboxInputKind.Search;
        }

        /// <summary>True when the (trimmed) text should be navigated to rather than searched.</summary>
        public static bool IsUrlLike(string text)
        {
            string t = text.Trim();
            if (t.Length == 0 || t.Any(char.IsWhiteSpace))
                return false;
            return SchemeSlashesRegex().IsMatch(t)
                || HasKnownSingleColonScheme(t)
                || HostPortRegex().IsMatch(t)
                || LocalHostRegex().IsMatch(t)
                || t.Contains('.');
        }

        private static bool HasKnownSingleColonScheme(string t)
        {
            int colon = t.IndexOf(':');
            return colon > 0
                && KnownSingleColonSchemes.Contains(t[..colon], StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Text that looks like it holds a secret: URL userinfo, "password=...",
        /// well-known token shapes, long opaque strings, card-number-like digit runs.
        /// Such text must never be sent to a remote suggest endpoint.
        /// </summary>
        public static bool LooksSensitive(string? text)
        {
            string t = text?.Trim() ?? "";
            if (t.Length == 0)
                return false;

            int schemeEnd = t.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd >= 0 && UserInfoRegex().IsMatch(t[schemeEnd..]))
                return true;
            if (UserInfoRegex().IsMatch(t))
                return true;
            if (SecretAssignmentRegex().IsMatch(t))
                return true;
            if (t.Contains("-----BEGIN", StringComparison.Ordinal))
                return true;
            if (TokenPrefixRegex().IsMatch(t) || LongOpaqueRegex().IsMatch(t))
                return true;

            int digitCount = t.Count(char.IsDigit);
            bool onlyDigitsAndSeparators = t.All(c => char.IsDigit(c) || c is ' ' or '-');
            return onlyDigitsAndSeparators && digitCount is >= 13 and <= 19;
        }

        /// <summary>
        /// Whether keystrokes may be sent to the search engine's suggest endpoint:
        /// plain search text only - not URLs, local paths, internal pages or
        /// anything credential-like.
        /// </summary>
        public static bool AllowsRemoteSuggestions(string? text)
        {
            string t = text?.Trim() ?? "";
            return t.Length is > 0 and <= 256
                && Classify(t) == OmniboxInputKind.Search
                && !LooksSensitive(t);
        }

        /// <summary>
        /// The URL Enter navigates to for the given text (see class remarks).
        /// searchUrlTemplate uses %s as the query placeholder.
        /// </summary>
        public static string ToNavigationUrl(string text, string searchUrlTemplate = SearchEngines.DefaultUrlTemplate)
        {
            string t = text.Trim();
            if (t.Length == 0)
                return t;

            if (SchemeSlashesRegex().IsMatch(t) || HasKnownSingleColonScheme(t)
                || InternalSchemeRegex().IsMatch(t) || FilePathRegex().IsMatch(t))
                return t;

            if (!t.Any(char.IsWhiteSpace))
            {
                // Local servers speak plain http; a bare IP (no port) keeps NormalizeUrl's https.
                if (HttpLocalRegex().IsMatch(t))
                    return "http://" + t;
                if (HostPortRegex().IsMatch(t))
                    return "https://" + t;
                if (t.Contains('.'))
                    return "https://" + t;
            }

            return ToSearchUrl(t, searchUrlTemplate);
        }

        public static string ToSearchUrl(string query, string searchUrlTemplate) =>
            searchUrlTemplate.Replace("%s", Uri.EscapeDataString(query));

        /// <summary>
        /// Ctrl+Enter: a single bare word becomes https://www.word.com; null when
        /// the text is not a bare word.
        /// </summary>
        public static string? ToCtrlEnterUrl(string text)
        {
            string t = text.Trim();
            if (t.Length == 0 || t.Any(c => char.IsWhiteSpace(c) || c is '.' or '/' or ':' or '\\' or '?' or '#' or '@'))
                return null;
            return $"https://www.{t}.com";
        }

        /// <summary>Questions are offered "Ask Kagi".</summary>
        public static bool LooksLikeQuestion(string text)
        {
            string t = text.Trim();
            if (t.EndsWith('?'))
                return t.Length > 1;
            string[] starters =
                ["who", "what", "when", "where", "why", "how", "is", "are", "can", "does", "do", "should", "which", "will"];
            int space = t.IndexOf(' ');
            return space > 0 && t.Count(c => c == ' ') >= 1
                && starters.Contains(t[..space], StringComparer.OrdinalIgnoreCase);
        }
    }
}
