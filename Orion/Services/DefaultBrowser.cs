using Microsoft.Win32;
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace Orion
{
    /// <summary>
    /// Default-browser state and registration. Windows does not let an app
    /// make itself the default silently, so registering only makes Vela
    /// selectable: the user confirms in Settings → Default apps.
    /// </summary>
    internal static class DefaultBrowser
    {
        private const string UserChoiceKeyFormat =
            @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{0}\UserChoice";
        private const string PackageFamilyPrefix = "Vela.Browser_";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        private const int SHCNE_ASSOCCHANGED = 0x08000000;
        private const int APPMODEL_ERROR_NO_PACKAGE = 15700;

        /// <summary>True for the MSIX build (identity from the package), false for unpackaged installs.</summary>
        public static bool IsPackaged
        {
            get
            {
                uint length = 0;
                return GetCurrentPackageFullName(ref length, null) != APPMODEL_ERROR_NO_PACKAGE;
            }
        }

        /// <summary>
        /// Whether Vela is the user's default for both http and https. Reads the
        /// per-user choice (UserChoice\ProgId); an unpackaged Vela owns the
        /// VelaHTML ProgId, and the packaged build's ProgId (an AppX hash)
        /// is recognized by the AppUserModelID it declares.
        /// </summary>
        public static bool IsDefault() => OwnsScheme("http") && OwnsScheme("https");

        private static bool OwnsScheme(string scheme)
        {
            try
            {
                using RegistryKey? choice = Registry.CurrentUser.OpenSubKey(string.Format(UserChoiceKeyFormat, scheme));
                if (choice?.GetValue("ProgId") is not string progId || progId.Length == 0)
                    return false;
                if (string.Equals(progId, DefaultBrowserRegistration.ProgId, StringComparison.OrdinalIgnoreCase))
                    return true;
                using RegistryKey? application = Registry.ClassesRoot.OpenSubKey(progId + @"\Application");
                return application?.GetValue("AppUserModelID") is string aumid
                    && aumid.StartsWith(PackageFamilyPrefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                OrionBackend.LogWarning($"DefaultBrowser: could not read the {scheme} association: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Writes the per-user registration (unpackaged installs only — the MSIX
        /// declares its associations in the manifest) and tells the shell.
        /// </summary>
        public static bool Register()
        {
            if (IsPackaged)
                return true;
            if (Environment.ProcessPath is not string exePath)
                return false;
            try
            {
                foreach (RegistryEntry entry in DefaultBrowserRegistration.Build(
                    exePath, "Vela, a dual-engine web browser for Windows"))
                {
                    using RegistryKey key = Registry.CurrentUser.CreateSubKey(entry.KeyPath);
                    key.SetValue(entry.ValueName ?? "", entry.Value, RegistryValueKind.String);
                }
                SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
            catch (Exception ex)
            {
                OrionBackend.LogError($"DefaultBrowser: registration failed: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Registers Vela, then opens Windows' Default apps page (preselecting Vela
        /// on Windows 11) so the user can confirm. Returns false if registration
        /// or opening Settings failed.
        /// </summary>
        public static async Task<bool> RequestDefaultAsync()
        {
            if (!Register())
                return false;
            string uri = IsPackaged
                ? "ms-settings:defaultapps"
                : "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(DefaultBrowserRegistration.ClientName);
            try
            {
                return await Windows.System.Launcher.LaunchUriAsync(new Uri(uri));
            }
            catch (Exception ex)
            {
                OrionBackend.LogError($"DefaultBrowser: could not open Settings: {ex}");
                return false;
            }
        }
    }
}
