using System;
using System.Runtime.InteropServices;

namespace Orion
{
    // In-page editing/selection helpers, JavaScript dialogs, spell-checking,
    // website-data clearing and settings reset. Native side:
    // OrionBackend/exports_browsing.cpp (+ ResetProfileSettings in exports.cpp).
    public static partial class OrionBackend
    {
        /// <summary>
        /// Result of RequestSelectedText: the main frame's selection as text
        /// (empty when none). Fires once per request while the view is alive.
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void SelectedTextReceivedCallback(
            long requestId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

        /// <summary>Mirrors JavaScriptDialogType in browser_engine_types.h.</summary>
        public enum JavaScriptDialogType
        {
            Alert = 0,
            Confirm = 1,
            Prompt = 2,
            BeforeUnload = 3,
        }

        /// <summary>
        /// The page raised alert/confirm/prompt/beforeunload. Return 1 when the
        /// dialog will be answered via RespondToJavaScriptDialog (possibly
        /// later), 0 to suppress it (the engine answers with the dismiss result).
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JavaScriptDialogRequestedCallback(
            int dialogType,
            [MarshalAs(UnmanagedType.LPWStr)] string originUrl,
            [MarshalAs(UnmanagedType.LPWStr)] string message,
            [MarshalAs(UnmanagedType.LPWStr)] string defaultPrompt,
            long requestId);

        /// <summary>A dialog being shown became moot (navigation/close); already resolved natively.</summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void JavaScriptDialogDismissedCallback(long requestId);

        /// <summary>Mirrors WebsiteDataType in browser_engine_types.h.</summary>
        [Flags]
        public enum WebsiteDataType
        {
            Cookies = 1,
            Cache = 2,
            Storage = 4,
        }

        /// <summary>Mirrors the scope argument of the native ResetProfileSettings.</summary>
        public enum ResetSettingsScope
        {
            General = 1,
            WebsiteSettings = 2,
            All = 3,
            PageTweaks = 4,
        }

        // Result arrives via BrowserCallbacks.SelectedTextReceived.
        [DllImport(OrionDll)]
        public static extern void RequestSelectedText(Win32.HWND hwnd, long requestId);

        // Resolves a dialog raised via BrowserCallbacks.JavaScriptDialogRequested.
        [DllImport(OrionDll)]
        public static extern void RespondToJavaScriptDialog(long requestId, int accept,
            [MarshalAs(UnmanagedType.LPWStr)] string? userInput);

        // Blink only (WebKit on Windows has no spell-checker); languages is a
        // comma-separated list such as "en-US,de", empty = engine default.
        [DllImport(OrionDll)]
        public static extern void SetSpellCheck(int enabled,
            [MarshalAs(UnmanagedType.LPWStr)] string languages);

        [DllImport(OrionDll)]
        public static extern void ClearWebsiteData(Win32.HWND hwnd, int flags);

        // Deletes stored settings so defaults apply on the next launch.
        [DllImport(OrionDll)]
        private static extern void ResetProfileSettings(long profileId, int scope);

        public static void ResetProfileSettings(long profileId, ResetSettingsScope scope) =>
            ResetProfileSettings(profileId, (int)scope);

        public static void ClearWebsiteData(Win32.HWND hwnd, WebsiteDataType types) =>
            ClearWebsiteData(hwnd, (int)types);
    }
}
