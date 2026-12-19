namespace Orion
{
    /// <summary>
    /// The single C# definition of the application identity. The native side
    /// has its own copy in OrionBackend/app_id.h (kVelaAppId); the two MUST
    /// stay equal, because the data folder (%LOCALAPPDATA%\&lt;AppId&gt;\...) is
    /// resolved by the native core while the single-instance names below are
    /// derived here.
    /// </summary>
    internal static class AppIdentity
    {
        /// <summary>Reverse-DNS app id; names the per-user data folder.</summary>
        public const string AppId = "io.github.alexmchadwick.vela";

        /// <summary>Prefix of kernel object names (mutexes, pipes) owned by this app.</summary>
        public const string ObjectNamePrefix = "Vela." + AppId;
    }
}
