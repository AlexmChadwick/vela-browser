using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Orion
{
    /// <summary>
    /// CSV writer (and a small RFC 4180 reader) for password export. The layout is the one Chrome and Edge use
    /// (<c>name,url,username,password,note</c>); an extra trailing <c>otpauth</c> column is added only when some
    /// entry has a TOTP secret, matching the column the core importer already understands. Fields are never
    /// altered (no spreadsheet-formula prefixing), only quoted when needed, so a round trip is lossless.
    /// </summary>
    public static class PasswordCsv
    {
        public const string BaseHeader = "name,url,username,password,note";

        private static readonly char[] s_quoteTriggers = [',', '"', '\r', '\n'];

        public static string Write(IEnumerable<PasswordEntry> entries)
        {
            List<PasswordEntry> list = entries.ToList();
            bool withOtp = list.Any(e => !string.IsNullOrEmpty(e.VerificationKey));

            var sb = new StringBuilder();
            sb.Append(BaseHeader);
            if (withOtp)
                sb.Append(",otpauth");
            sb.Append("\r\n");

            foreach (PasswordEntry e in list)
            {
                sb.Append(Escape(NameForUrl(e.Url))).Append(',');
                sb.Append(Escape(e.Url)).Append(',');
                sb.Append(Escape(e.Username)).Append(',');
                sb.Append(Escape(e.Password)).Append(',');
                sb.Append(Escape(string.Empty));  // note: the password store has no notes field
                if (withOtp)
                    sb.Append(',').Append(Escape(OtpAuth(e)));
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>Quotes a field when it contains a comma, quote, CR/LF or leading/trailing space.</summary>
        public static string Escape(string field)
        {
            bool needsQuotes = field.Length > 0
                && (field.IndexOfAny(s_quoteTriggers) >= 0 || field[0] == ' ' || field[^1] == ' ');
            return needsQuotes ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;
        }

        private static string NameForUrl(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && !string.IsNullOrEmpty(uri.Host) ? uri.Host : url;

        private static string OtpAuth(PasswordEntry e)
        {
            if (string.IsNullOrEmpty(e.VerificationKey))
                return string.Empty;
            return $"otpauth://totp/{Uri.EscapeDataString(NameForUrl(e.Url))}:{Uri.EscapeDataString(e.Username)}"
                 + $"?secret={e.VerificationKey}";
        }

        /// <summary>Parses CSV text (CRLF or LF, quoted fields with embedded commas/newlines/doubled quotes, optional BOM).</summary>
        public static List<List<string>> Parse(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            bool fieldStarted = false;

            int i = text.Length > 0 && text[0] == '﻿' ? 1 : 0;
            for (; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                    continue;
                }

                switch (c)
                {
                    case '"':
                        inQuotes = true;
                        fieldStarted = true;
                        break;
                    case ',':
                        row.Add(field.ToString());
                        field.Clear();
                        fieldStarted = true;
                        break;
                    case '\r':
                        break;
                    case '\n':
                        if (fieldStarted || field.Length > 0 || row.Count > 0)
                        {
                            row.Add(field.ToString());
                            rows.Add(row);
                        }
                        row = [];
                        field.Clear();
                        fieldStarted = false;
                        break;
                    default:
                        field.Append(c);
                        fieldStarted = true;
                        break;
                }
            }

            if (fieldStarted || field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                rows.Add(row);
            }
            return rows;
        }
    }
}
