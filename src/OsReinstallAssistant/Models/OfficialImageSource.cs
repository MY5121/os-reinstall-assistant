using System.IO;
using System.Security.Cryptography;

namespace OsReinstallAssistant.Models;

public enum ManifestSignatureFormat
{
    Detached,
    ClearSigned
}

public sealed record OfficialImageSource(
    string Distribution,
    string Version,
    string Architecture,
    string DesktopEnvironment,
    Uri ImageUri,
    Uri ManifestUri,
    Uri SignatureUri,
    IReadOnlyList<Uri> PublicKeyUris,
    IReadOnlySet<string> TrustedFingerprints,
    HashAlgorithmName ImageHashAlgorithm,
    ManifestSignatureFormat SignatureFormat,
    string? ManifestImageFileName = null)
{
    public string ImageFileName => ManifestImageFileName ?? Path.GetFileName(ImageUri.AbsolutePath);

    public IReadOnlySet<string> OfficialSourceHosts
    {
        get
        {
            var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ImageUri.Host,
                ManifestUri.Host,
                SignatureUri.Host
            };
            foreach (Uri keyUri in PublicKeyUris)
            {
                hosts.Add(keyUri.Host);
            }

            return hosts;
        }
    }
}
