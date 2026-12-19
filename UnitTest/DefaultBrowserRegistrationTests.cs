using System.Linq;
using Xunit;

namespace Orion
{
    public class DefaultBrowserRegistrationTests
    {
        private const string Exe = @"C:\Program Files\Vela\Vela.exe";

        private static string? Find(string key, string? name) =>
            DefaultBrowserRegistration.Build(Exe, "desc")
                .SingleOrDefault(e => e.KeyPath == key && e.ValueName == name)?.Value;

        [Fact]
        public void OpenCommand_QuotesExeAndPlaceholder() =>
            Assert.Equal("\"C:\\Program Files\\Vela\\Vela.exe\" \"%1\"",
                Find(@"Software\Classes\VelaHTML\shell\open\command", null));

        [Theory]
        [InlineData("http")]
        [InlineData("https")]
        public void UrlAssociations_PointAtProgId(string scheme) =>
            Assert.Equal("VelaHTML", Find(DefaultBrowserRegistration.CapabilitiesKey + @"\URLAssociations", scheme));

        [Theory]
        [InlineData(".htm")]
        [InlineData(".html")]
        [InlineData(".shtml")]
        [InlineData(".xht")]
        [InlineData(".xhtml")]
        [InlineData(".svg")]
        [InlineData(".pdf")]
        [InlineData(".webp")]
        public void FileAssociations_PointAtProgId(string extension) =>
            Assert.Equal("VelaHTML", Find(DefaultBrowserRegistration.CapabilitiesKey + @"\FileAssociations", extension));

        [Fact]
        public void RegisteredApplications_PointsAtCapabilities() =>
            Assert.Equal(@"Software\Clients\StartMenuInternet\Vela\Capabilities",
                Find(@"Software\RegisteredApplications", "Vela"));

        [Fact]
        public void Capabilities_HaveNameAndDescription()
        {
            Assert.Equal("Vela", Find(DefaultBrowserRegistration.CapabilitiesKey, "ApplicationName"));
            Assert.Equal("desc", Find(DefaultBrowserRegistration.CapabilitiesKey, "ApplicationDescription"));
        }
    }
}
