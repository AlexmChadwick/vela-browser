using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Orion
{
    /// <summary>
    /// Builds suggest-endpoint URLs and parses the OpenSearch suggestions JSON
    /// format: ["query", ["suggestion 1", "suggestion 2", ...], ...optional extras].
    /// Never throws on malformed input.
    /// </summary>
    public static class SearchSuggestParser
    {
        public const int MaxResponseChars = 256 * 1024;
        private const int MaxSuggestionLength = 200;

        public static string BuildUrl(string template, string query) =>
            template.Replace("%s", Uri.EscapeDataString(query));

        /// <summary>
        /// Suggest endpoints must be HTTPS: keystrokes never go out in clear text.
        /// </summary>
        public static bool IsAllowedTemplate(string? template) =>
            !string.IsNullOrEmpty(template)
            && template.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && template.Contains("%s", StringComparison.Ordinal);

        public static IReadOnlyList<string> Parse(string? json, int max = 10)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxResponseChars || max <= 0)
                return [];

            try
            {
                var options = new JsonDocumentOptions
                {
                    MaxDepth = 8,
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                };
                using var doc = JsonDocument.Parse(json.TrimStart('﻿'), options);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2)
                    return [];

                JsonElement list = root[1];
                if (list.ValueKind != JsonValueKind.Array)
                    return [];

                var result = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonElement item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                        continue;
                    string s = Clean(item.GetString());
                    if (s.Length == 0 || s.Length > MaxSuggestionLength || !seen.Add(s))
                        continue;
                    result.Add(s);
                    if (result.Count >= max)
                        break;
                }
                return result;
            }
            catch (JsonException)
            {
                return [];
            }
            catch (InvalidOperationException)
            {
                return [];
            }
        }

        private static string Clean(string? s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            foreach (char c in s)
            {
                if (char.IsControl(c))
                    return "";
            }
            return s.Trim();
        }
    }
}
