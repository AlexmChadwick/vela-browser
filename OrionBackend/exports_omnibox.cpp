// Address-bar (omnibox) exports. Kept out of exports.cpp to limit merge
// conflicts; the core handle comes from orionOmniboxCoreApi() (exports.cpp).
#include "pch.h"
#include "core/core_api.h"
#include "core/dto/history_entry_dto.h"

#include <cstdint>
#include <memory>
#include <string>
#include <vector>

std::shared_ptr<orion::CoreApi> orionOmniboxCoreApi();

// One history address aggregated over all of its visits. All strings point
// into storage owned by the exporter and are valid only during the callback.
struct HistorySuggestionNative {
    const char* address;
    const char* website;       // title of the most recent visit
    int64_t visit_count;
    int64_t last_visited_at;   // unix seconds, UTC
    const char* entry_ids;     // comma-separated history entry ids (every visit row)
};

typedef void(__cdecl* HistorySuggestionsCallback)(
    int64_t request_id, const HistorySuggestionNative* items, int32_t count);

// Asynchronously looks up history matching `text` (substring of address or
// title) for the address bar. Never blocks and never pumps the run loop: the
// callback fires exactly once, on the UI thread, from a run-loop tick (or
// synchronously with count 0 when the request cannot be made). `request_id`
// is echoed back so the caller can drop superseded replies.
extern "C" __declspec(dllexport) void SearchHistorySuggestions(
    int64_t profile_id, const char* text, int32_t limit, int64_t request_id,
    HistorySuggestionsCallback callback)
{
    if (!callback)
        return;

    std::shared_ptr<orion::CoreApi> core = orionOmniboxCoreApi();
    if (!core || profile_id == 0 || !text || !*text) {
        callback(request_id, nullptr, 0);
        return;
    }

    orion::HistorySuggestionsQuery q;
    q.profile_id = orion::ProfileId(profile_id);
    q.text = text;
    q.limit = limit > 0 ? limit : 60;

    core->get_history_suggestions(std::move(q),
        [callback, request_id](orion::GetHistorySuggestionsReply reply) {
            if (reply.err || reply.suggestions.empty()) {
                callback(request_id, nullptr, 0);
                return;
            }

            std::vector<std::string> id_lists;
            id_lists.reserve(reply.suggestions.size());
            for (const orion::HistorySuggestionDto& s : reply.suggestions) {
                std::string ids;
                for (const orion::HistoryEntryId& id : s.entry_ids) {
                    if (!ids.empty())
                        ids += ',';
                    ids += std::to_string((int64_t)id);
                }
                id_lists.push_back(std::move(ids));
            }

            std::vector<HistorySuggestionNative> items;
            items.reserve(reply.suggestions.size());
            for (size_t i = 0; i < reply.suggestions.size(); i++) {
                const orion::HistorySuggestionDto& s = reply.suggestions[i];
                HistorySuggestionNative n{};
                n.address = s.address.c_str();
                n.website = s.website.c_str();
                n.visit_count = s.visit_count;
                n.last_visited_at = (int64_t)s.last_visited_at;
                n.entry_ids = id_lists[i].c_str();
                items.push_back(n);
            }
            callback(request_id, items.data(), static_cast<int32_t>(items.size()));
        });
}
