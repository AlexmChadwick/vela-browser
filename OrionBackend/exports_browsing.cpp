#include "pch.h"
#include "browser_engine.h"
#include "engine_loader.h"

// Facade exports for in-page editing/selection helpers, JavaScript dialogs,
// spell-checking and website-data clearing. They forward to the loaded engine
// plugin like the view-control exports in exports.cpp.

// Requests the main frame's current selection as text. The result arrives via
// the view's selectedTextReceived callback with the same requestId, exactly
// once while the view is alive (empty text when nothing is selected).
extern "C" __declspec(dllexport) void RequestSelectedText(HWND hwnd, int64_t requestId)
{
    if (BrowserEngine* engine = orionLoadedEngine())
        engine->requestSelectedText(hwnd, requestId);
}

// Resolves a JavaScript dialog raised via a view's javaScriptDialogRequested
// callback. accept=0 cancels (beforeunload: stay on the page). userInput is
// prompt()'s text and may be null. Ids whose view is already gone or whose
// dialog was dismissed are ignored.
extern "C" __declspec(dllexport) void RespondToJavaScriptDialog(
    int64_t requestId, int32_t accept, const wchar_t* userInput)
{
    if (BrowserEngine* engine = orionLoadedEngine())
        engine->respondToJavaScriptDialog(requestId, accept != 0, userInput);
}

// Spell-checking while typing (Blink only; a no-op on WebKit, whose Windows
// port has no spell-checker). languages: comma-separated dictionary names
// such as "en-US,de"; empty = the engine default. Safe before any view exists:
// the engine latches the value and applies it once it is initialized.
extern "C" __declspec(dllexport) void SetSpellCheck(int32_t enabled, const wchar_t* languages)
{
    if (BrowserEngine* engine = orionLoadedEngine())
        engine->setSpellCheck(enabled != 0, languages ? languages : L"");
}

// Removes website data for the profile the view belongs to. flags is a
// WebsiteDataType bitmask (cookies = 1, cache = 2, storage = 4).
extern "C" __declspec(dllexport) void ClearWebsiteData(HWND hwnd, int32_t flags)
{
    if (BrowserEngine* engine = orionLoadedEngine())
        engine->clearWebsiteData(hwnd, flags);
}
