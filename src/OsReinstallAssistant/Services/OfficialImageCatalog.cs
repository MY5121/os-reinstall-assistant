using System.Security.Cryptography;
using OsReinstallAssistant.Models;

namespace OsReinstallAssistant.Services;

public static class OfficialImageCatalog
{
    private static readonly IReadOnlySet<string> UbuntuFingerprints =
        Fingerprints("843938DF228D22F7B3742BC0D94AA3F0EFE21092");

    private static readonly IReadOnlySet<string> MintFingerprints =
        Fingerprints("27DEB15644C6B3CF3BD7D291300F846BA25BAE09");

    private static readonly IReadOnlySet<string> FedoraFingerprints =
        Fingerprints("4F50A6114CD5C6976A7F1179655A4B02F577861E");

    private static readonly IReadOnlySet<string> DebianFingerprints =
        Fingerprints(
            "10460DAD76165AD81FBC0CE9988021A964E6EA7D",
            "DF9B9C49EAA9298432589D76DA87E80D6294BE9B",
            "F41D30342F3546695F65C66942468F4009EA8AC3");

    private static readonly IReadOnlySet<string> OpenSuseFingerprints =
        Fingerprints("AD485664E901B867051AB15F35A2F86E29B700A4");

    public static OfficialImageSource Resolve(OperatingSystemChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);

        return choice.Name switch
        {
            "Ubuntu Desktop" => ResolveUbuntu(choice),
            "Linux Mint" => ResolveMint(choice),
            "Fedora Workstation" => ResolveFedora(choice),
            "Debian" => ResolveDebian(choice),
            "openSUSE" => ResolveOpenSuse(choice),
            _ => throw new ArgumentOutOfRangeException(nameof(choice), "This operating system does not have a supported image download.")
        };
    }

    private static OfficialImageSource ResolveUbuntu(OperatingSystemChoice choice)
    {
        string version = choice.Version switch
        {
            "26.04 LTS" => "26.04",
            "26.10" => "26.10",
            "24.04 LTS" => "24.04",
            _ => throw new ArgumentOutOfRangeException(nameof(choice), "Unsupported Ubuntu release.")
        };
        string imageName = version == "24.04"
            ? "ubuntu-24.04.5.1-desktop-amd64.iso"
            : $"ubuntu-{version}-desktop-amd64.iso";

        Uri directory = Https($"https://releases.ubuntu.com/{version}/");
        return Create(
            choice,
            imageName,
            directory,
            "SHA256SUMS",
            "SHA256SUMS.gpg",
            [
                Https("https://keyserver.ubuntu.com/pks/lookup?op=get&search=0x843938DF228D22F7B3742BC0D94AA3F0EFE21092")
            ],
            UbuntuFingerprints,
            HashAlgorithmName.SHA256,
            ManifestSignatureFormat.Detached);
    }

    private static OfficialImageSource ResolveMint(OperatingSystemChoice choice)
    {
        string edition = choice.DesktopEnvironment switch
        {
            "Cinnamon" => "cinnamon",
            "MATE" => "mate",
            "Xfce" => "xfce",
            _ => throw new ArgumentOutOfRangeException(nameof(choice), "Unsupported Linux Mint edition.")
        };

        string version = choice.Version switch
        {
            "22.3" => "22.3",
            _ => throw new ArgumentOutOfRangeException(nameof(choice), "Unsupported Linux Mint release.")
        };

        Uri imageDirectory = Https($"https://mirrors.edge.kernel.org/linuxmint/stable/{version}/");
        Uri manifestDirectory = Https($"https://mirrors.edge.kernel.org/linuxmint/stable/{version}/");
        return Create(
            choice,
            $"linuxmint-{version}-{edition}-64bit.iso",
            imageDirectory,
            "sha256sum.txt",
            "sha256sum.txt.gpg",
            [
                Https("https://keys.openpgp.org/vks/v1/by-fingerprint/27DEB15644C6B3CF3BD7D291300F846BA25BAE09")
            ],
            MintFingerprints,
            HashAlgorithmName.SHA256,
            ManifestSignatureFormat.Detached,
            manifestDirectory);
    }

    private static OfficialImageSource ResolveFedora(OperatingSystemChoice choice)
    {
        string architecture = choice.Architecture switch
        {
            "x86_64" => "x86_64",
            "ARM64" => "aarch64",
            _ => throw new ArgumentOutOfRangeException(nameof(choice), "Unsupported Fedora architecture.")
        };

        string imageName = architecture == "x86_64"
            ? "Fedora-Workstation-Live-45-1.4.x86_64.iso"
            : "Fedora-Workstation-Live-45-1.4.aarch64.iso";
        string manifestName = architecture == "x86_64"
            ? "Fedora-Workstation-45-1.4-x86_64-CHECKSUM"
            : "Fedora-Workstation-45-1.4-aarch64-CHECKSUM";
        Uri imageDirectory = Https($"https://download.fedoraproject.org/pub/fedora/linux/releases/45/Workstation/{architecture}/iso/");
        Uri manifestDirectory = Https($"https://dl.fedoraproject.org/pub/fedora/linux/releases/45/Workstation/{architecture}/iso/");

        return Create(
            choice,
            imageName,
            imageDirectory,
            manifestName,
            manifestName,
            [Https("https://fedoraproject.org/fedora.pgp")],
            FedoraFingerprints,
            HashAlgorithmName.SHA256,
            ManifestSignatureFormat.ClearSigned,
            manifestDirectory);
    }

    private static OfficialImageSource ResolveDebian(OperatingSystemChoice choice)
    {
        string desktop = choice.DesktopEnvironment switch
        {
            "GNOME" => "gnome",
            "KDE Plasma" => "kde",
            "Cinnamon" => "cinnamon",
            "LXDE" => "lxde",
            "LXQt" => "lxqt",
            "MATE" => "mate",
            "Xfce" => "xfce",
            _ => throw new ArgumentOutOfRangeException(nameof(choice), "Unsupported Debian desktop image.")
        };

        Uri directory = Https("https://cdimage.debian.org/debian-cd/current-live/amd64/iso-hybrid/");
        return Create(
            choice,
            $"debian-live-13.8.0-amd64-{desktop}.iso",
            directory,
            "SHA512SUMS",
            "SHA512SUMS.sign",
            [
                Https("https://keys.openpgp.org/vks/v1/by-fingerprint/10460DAD76165AD81FBC0CE9988021A964E6EA7D"),
                Https("https://keys.openpgp.org/vks/v1/by-fingerprint/DF9B9C49EAA9298432589D76DA87E80D6294BE9B"),
                Https("https://keys.openpgp.org/vks/v1/by-fingerprint/F41D30342F3546695F65C66942468F4009EA8AC3")
            ],
            DebianFingerprints,
            HashAlgorithmName.SHA512,
            ManifestSignatureFormat.Detached);
    }

    private static OfficialImageSource ResolveOpenSuse(OperatingSystemChoice choice)
    {
        string path;
        string imageName;
        string? manifestImageFileName = null;
        if (choice.Version == "Tumbleweed")
        {
            path = "https://download.opensuse.org/tumbleweed/iso/";
            imageName = "openSUSE-Tumbleweed-DVD-x86_64-Current.iso";
            manifestImageFileName = "openSUSE-Tumbleweed-DVD-x86_64-Snapshot20261212-Media.iso";
        }
        else if (choice.Version == "Leap 16.1")
        {
            path = "https://download.opensuse.org/distribution/leap/16.1/offline/";
            imageName = "Leap-16.1-offline-installer-x86_64.install.iso";
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(choice), "Unsupported openSUSE release.");
        }

        Uri directory = Https(path);
        bool tumbleweed = choice.Version == "Tumbleweed";
        string checksumName = tumbleweed ? $"{imageName}.sha256" : $"{imageName}.sha512";
        string signatureName = $"{checksumName}.asc";
        return Create(
            choice,
            imageName,
            directory,
            checksumName,
            signatureName,
            [
                Https("https://keys.openpgp.org/vks/v1/by-fingerprint/AD485664E901B867051AB15F35A2F86E29B700A4")
            ],
            OpenSuseFingerprints,
            tumbleweed ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512,
            ManifestSignatureFormat.Detached,
            manifestImageFileName: manifestImageFileName);
    }

    private static OfficialImageSource Create(
        OperatingSystemChoice choice,
        string imageName,
        Uri imageDirectory,
        string manifestName,
        string signatureName,
        IReadOnlyList<Uri> keyUris,
        IReadOnlySet<string> fingerprints,
        HashAlgorithmName imageHashAlgorithm,
        ManifestSignatureFormat signatureFormat,
        Uri? manifestDirectory = null,
        string? manifestImageFileName = null)
    {
        Uri manifestBase = manifestDirectory ?? imageDirectory;
        return new OfficialImageSource(
            choice.Name,
            choice.Version,
            choice.Architecture,
            choice.DesktopEnvironment,
            new Uri(imageDirectory, Uri.EscapeDataString(imageName)),
            new Uri(manifestBase, Uri.EscapeDataString(manifestName)),
            new Uri(manifestBase, Uri.EscapeDataString(signatureName)),
            keyUris,
            fingerprints,
            imageHashAlgorithm,
            signatureFormat,
            manifestImageFileName);
    }

    private static IReadOnlySet<string> Fingerprints(params string[] values) =>
        new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);

    private static Uri Https(string value)
    {
        var uri = new Uri(value, UriKind.Absolute);
        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Official download sources must use HTTPS.");
        }

        return uri;
    }
}
