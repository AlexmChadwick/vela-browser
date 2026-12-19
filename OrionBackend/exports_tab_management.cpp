#include "pch.h"
#include "browser_engine.h"
#include "engine_loader.h"

// Facade exports for tab management (audio muting). Window and tab-tree
// operations live in C# on top of the core module's existing tab/window
// exports (exports.cpp), so only engine-backed operations are exported here.

// Mutes (muted != 0) or unmutes the view's audio output. Sticky for the
// view's lifetime. The view keeps reporting playback through
// BrowserCallbacks.audioStateChanged while muted. Unknown HWNDs are ignored.
extern "C" __declspec(dllexport) void SetAudioMuted(HWND hwnd, int32_t muted)
{
    if (BrowserEngine* engine = orionLoadedEngine())
        engine->setAudioMuted(hwnd, muted != 0);
}
