using System.Text;

namespace Orion
{
    /// <summary>Formats a page as a Markdown inline link, <c>[title](url)</c>.</summary>
    public static class MarkdownLink
    {
        /// <summary>
        /// Escapes the characters that would end the link text early or turn
        /// into formatting (backslash, brackets) and flattens line breaks. An
        /// empty title falls back to the URL itself. Spaces and parentheses
        /// in the URL are percent-encoded so they cannot end the link target.
        /// </summary>
        public static string Format(string? title, string url)
        {
            string text = string.IsNullOrWhiteSpace(title) ? url : title;
            var label = new StringBuilder(text.Length + 8);
            foreach (char c in text)
            {
                switch (c)
                {
                    case '\\':
                    case '[':
                    case ']':
                        _ = label.Append('\\').Append(c);
                        break;
                    case '\r':
                    case '\n':
                    case '\t':
                        // Collapse runs of whitespace controls to one space.
                        if (label.Length == 0 || label[^1] != ' ')
                            _ = label.Append(' ');
                        break;
                    default:
                        _ = label.Append(c);
                        break;
                }
            }

            var target = new StringBuilder(url.Length + 8);
            foreach (char c in url)
            {
                switch (c)
                {
                    case ' ':
                        _ = target.Append("%20");
                        break;
                    case '(':
                        _ = target.Append("%28");
                        break;
                    case ')':
                        _ = target.Append("%29");
                        break;
                    case '<':
                        _ = target.Append("%3C");
                        break;
                    case '>':
                        _ = target.Append("%3E");
                        break;
                    default:
                        _ = target.Append(c);
                        break;
                }
            }
            return $"[{label.ToString().Trim()}]({target})";
        }
    }
}
