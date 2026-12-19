using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Orion
{
    /// <summary>
    /// Mirrors HistorySuggestionNative in OrionBackend/exports_omnibox.cpp.
    /// Strings are owned by the exporter and valid only during the callback.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HistorySuggestionNative
    {
        public IntPtr address;          // const char* UTF-8
        public IntPtr website;          // const char* UTF-8
        public long visit_count;
        public long last_visited_at;    // unix seconds, UTC
        public IntPtr entry_ids;        // const char* UTF-8, comma-separated ids
    }

    public static partial class OrionBackend
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void HistorySuggestionsNativeCallback(long requestId, IntPtr items, int count);

        private static class OmniboxNative
        {
            [DllImport(OrionDll)]
            public static extern void SearchHistorySuggestions(
                long profileId,
                [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
                int limit,
                long requestId,
                HistorySuggestionsNativeCallback callback);
        }

        // One static delegate: stays rooted for the process lifetime, so replies
        // that arrive after their request was cancelled can never hit a collected
        // thunk. Touched on the UI thread only (requests and replies both).
        private static readonly HistorySuggestionsNativeCallback s_historySuggestionsCallback = OnHistorySuggestions;
        private static readonly Dictionary<long, TaskCompletionSource<IReadOnlyList<HistoryCandidate>>> s_pendingHistorySuggestions = [];
        private static long s_nextHistorySuggestionsRequestId;

        /// <summary>
        /// Looks up history matching <paramref name="text"/> (substring of address or
        /// title), aggregated per address. Fully asynchronous: the core answers from
        /// a run-loop tick, nothing pumps or blocks. Cancelling drops the reply.
        /// Call on the UI thread.
        /// </summary>
        public static Task<IReadOnlyList<HistoryCandidate>> SearchHistorySuggestionsAsync(
            long profileId, string text, int limit, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled<IReadOnlyList<HistoryCandidate>>(cancellationToken);

            long id = ++s_nextHistorySuggestionsRequestId;
            var tcs = new TaskCompletionSource<IReadOnlyList<HistoryCandidate>>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            s_pendingHistorySuggestions[id] = tcs;

            _ = cancellationToken.Register(() =>
            {
                if (s_pendingHistorySuggestions.Remove(id))
                    _ = tcs.TrySetCanceled(cancellationToken);
            });

            OmniboxNative.SearchHistorySuggestions(profileId, text, limit, id, s_historySuggestionsCallback);
            return tcs.Task;
        }

        private static void OnHistorySuggestions(long requestId, IntPtr items, int count)
        {
            if (!s_pendingHistorySuggestions.Remove(requestId, out TaskCompletionSource<IReadOnlyList<HistoryCandidate>>? tcs))
                return; // cancelled meanwhile

            var result = new List<HistoryCandidate>(Math.Max(count, 0));
            if (items != IntPtr.Zero)
            {
                int structSize = Marshal.SizeOf<HistorySuggestionNative>();
                for (int i = 0; i < count; i++)
                {
                    HistorySuggestionNative n = Marshal.PtrToStructure<HistorySuggestionNative>(items + (i * structSize));
                    result.Add(new HistoryCandidate(
                        Marshal.PtrToStringUTF8(n.address) ?? "",
                        Marshal.PtrToStringUTF8(n.website) ?? "",
                        (int)Math.Min(n.visit_count, int.MaxValue),
                        DateTimeOffset.FromUnixTimeSeconds(n.last_visited_at).UtcDateTime,
                        HistoryCandidate.ParseEntryIds(Marshal.PtrToStringUTF8(n.entry_ids))));
                }
            }
            _ = tcs.TrySetResult(result);
        }
    }
}
