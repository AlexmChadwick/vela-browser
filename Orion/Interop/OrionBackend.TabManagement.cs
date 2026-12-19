using System.Runtime.InteropServices;

namespace Orion
{
    public static partial class OrionBackend
    {
        // Mutes or unmutes the view's audio output. Sticky for the view's
        // lifetime (survives navigations). The view keeps reporting playback
        // through BrowserCallbacks.AudioStateChanged while muted.
        [DllImport(OrionDll, EntryPoint = "SetAudioMuted")]
        private static extern void SetAudioMutedNative(Win32.HWND hwnd, int muted);

        public static void SetAudioMuted(Win32.HWND hwnd, bool muted) =>
            SetAudioMutedNative(hwnd, muted ? 1 : 0);
    }
}
