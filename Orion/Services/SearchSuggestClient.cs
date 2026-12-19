using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Orion
{
    /// <summary>
    /// Fetches search suggestions from an engine's suggest endpoint (OpenSearch
    /// JSON). Callers must already have decided the text may be sent
    /// (OmniboxInput.AllowsRemoteSuggestions and the autocomplete setting); this
    /// class additionally refuses non-HTTPS endpoints. Requests carry no cookies
    /// or referrer, time out quickly, honour cancellation, and results are cached
    /// per (endpoint, query) for a short while.
    /// </summary>
    public sealed class SearchSuggestClient
    {
        public static readonly TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(1500);
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);
        private const int MaxCacheEntries = 64;

        private static readonly HttpClient Http = CreateClient();

        private readonly Dictionary<(string Template, string Query), (DateTime Stored, IReadOnlyList<string> Items)> _cache = [];

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 3,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
            };
            var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Vela");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/javascript", 0.5));
            return client;
        }

        /// <summary>Cached suggestions for the query, or null on a miss. UI thread only.</summary>
        public IReadOnlyList<string>? TryGetCached(string template, string query)
        {
            if (_cache.TryGetValue((template, query), out (DateTime Stored, IReadOnlyList<string> Items) entry)
                && DateTime.UtcNow - entry.Stored < CacheLifetime)
                return entry.Items;
            return null;
        }

        /// <summary>
        /// Suggestions for the query; empty on any failure, timeout or an
        /// endpoint that is not HTTPS. Throws OperationCanceledException only when
        /// cancellationToken is cancelled. UI thread only (touches the cache).
        /// </summary>
        public async Task<IReadOnlyList<string>> GetAsync(string template, string query, CancellationToken cancellationToken)
        {
            if (!SearchSuggestParser.IsAllowedTemplate(template))
                return [];

            IReadOnlyList<string>? cached = TryGetCached(template, query);
            if (cached != null)
                return cached;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);

            IReadOnlyList<string> items;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, SearchSuggestParser.BuildUrl(template, query));
                using HttpResponseMessage response = await Http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!response.IsSuccessStatusCode
                    || response.Content.Headers.ContentLength > SearchSuggestParser.MaxResponseChars)
                    return [];

                string body = await response.Content.ReadAsStringAsync(timeout.Token);
                items = SearchSuggestParser.Parse(body);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return []; // timed out
            }
            catch (HttpRequestException)
            {
                return [];
            }

            Store(template, query, items);
            return items;
        }

        private void Store(string template, string query, IReadOnlyList<string> items)
        {
            if (_cache.Count >= MaxCacheEntries)
            {
                DateTime now = DateTime.UtcNow;
                foreach ((string, string) key in _cache.Where(kv => now - kv.Value.Stored >= CacheLifetime).Select(kv => kv.Key).ToList())
                    _ = _cache.Remove(key);
                if (_cache.Count >= MaxCacheEntries)
                    _cache.Clear();
            }
            _cache[(template, query)] = (DateTime.UtcNow, items);
        }
    }
}
