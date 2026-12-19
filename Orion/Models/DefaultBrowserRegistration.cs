using System.Collections.Generic;

namespace Orion
{
    /// <summary>One registry value under HKEY_CURRENT_USER; a null name is the key's default value.</summary>
    public sealed record RegistryEntry(string KeyPath, string? ValueName, string Value);

    /// <summary>
    /// The per-user registry layout that makes an unpackaged install eligible
    /// as a default browser (a ProgId plus StartMenuInternet capabilities and
    /// a RegisteredApplications entry). Pure data: DefaultBrowser writes it.
    /// Windows 10/11 still requires the user to confirm the choice in
    /// Settings; registering only makes Vela appear there.
    /// </summary>
    public static class DefaultBrowserRegistration
    {
        public const string ProgId = "VelaHTML";
        public const string ClientName = "Vela";
        public const string ClientKey = @"Software\Clients\StartMenuInternet\" + ClientName;
        public const string CapabilitiesKey = ClientKey + @"\Capabilities";
        public const string RegisteredApplicationsKey = @"Software\RegisteredApplications";

        public static readonly string[] UrlSchemes = ["http", "https"];

        public static readonly string[] FileExtensions =
            [".htm", ".html", ".shtml", ".xht", ".xhtml", ".svg", ".pdf", ".webp"];

        /// <summary>The values to write for a Vela.exe at <paramref name="exePath"/>.</summary>
        public static IReadOnlyList<RegistryEntry> Build(string exePath, string description)
        {
            string quotedExe = $"\"{exePath}\"";
            string icon = $"{quotedExe},0";
            string progKey = $@"Software\Classes\{ProgId}";
            var entries = new List<RegistryEntry>
            {
                // The ProgId every association points at.
                new(progKey, null, "Vela HTML Document"),
                new(progKey, "FriendlyTypeName", "Vela HTML Document"),
                new($@"{progKey}\DefaultIcon", null, icon),
                new($@"{progKey}\shell\open\command", null, $"{quotedExe} \"%1\""),
                new($@"{progKey}\Application", "ApplicationName", ClientName),
                new($@"{progKey}\Application", "ApplicationDescription", description),
                new($@"{progKey}\Application", "ApplicationIcon", icon),

                // The browser client, as listed by Windows' default-apps UI.
                new(ClientKey, null, ClientName),
                new($@"{ClientKey}\DefaultIcon", null, icon),
                new($@"{ClientKey}\shell\open\command", null, quotedExe),
                new(CapabilitiesKey, "ApplicationName", ClientName),
                new(CapabilitiesKey, "ApplicationDescription", description),
                new(CapabilitiesKey, "ApplicationIcon", icon),
                new($@"{CapabilitiesKey}\StartMenu", "StartMenuInternet", ClientName),

                new(RegisteredApplicationsKey, ClientName, CapabilitiesKey),
            };
            foreach (string scheme in UrlSchemes)
                entries.Add(new($@"{CapabilitiesKey}\URLAssociations", scheme, ProgId));
            foreach (string extension in FileExtensions)
            {
                entries.Add(new($@"{CapabilitiesKey}\FileAssociations", extension, ProgId));
                // Lists Vela in the extension's "Open with" menu.
                entries.Add(new($@"Software\Classes\{extension}\OpenWithProgids", ProgId, ""));
            }
            return entries;
        }
    }
}
