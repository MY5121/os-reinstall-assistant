using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using OsReinstallAssistant.Models;
using OsReinstallAssistant.Services;

if (args.Length == 1 && args[0] == "--live-metadata")
{
    return await VerifyLiveMetadataAsync();
}

var tests = new (string Name, Action Run)[]
{
    ("catalog includes Windows and every requested Linux distribution", CatalogHasRequestedSystems),
    ("official image sources use HTTPS and pinned trust fingerprints", CatalogSourcesArePinned),
    ("Windows Recovery cannot open without explicit confirmation", WindowsRouteRequiresConfirmation),
    ("SHA-256 and SHA-512 entries are parsed by exact filename", ParsesPublishedHashes),
    ("Fedora signed checksum format is parsed by exact filename", ParsesFedoraChecksum),
    ("checksum parser rejects an image name that only matches by path suffix", RejectsPathLikeNames),
    ("signed manifest is accepted only from the pinned key", VerifiesPinnedManifestSignature),
    ("tampered manifest and untrusted signing key are rejected", RejectsUntrustedOrTamperedManifest)
};

int failures = 0;
foreach ((string name, Action run) in tests)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
    }
}

return failures == 0 ? 0 : 1;

static void CatalogHasRequestedSystems()
{
    string[] expected =
    [
        "Windows 11",
        "Ubuntu Desktop",
        "Linux Mint",
        "Fedora Workstation",
        "Debian",
        "openSUSE"
    ];
    Assert(expected.All(name => DistributionCatalog.Options.Any(option => option.Name == name)),
        "A requested OS is missing from the catalog.");
}

static void CatalogSourcesArePinned()
{
    foreach (DistributionOption option in DistributionCatalog.Options.Where(option => !option.IsWindows))
    {
        foreach (string version in option.Versions)
        foreach (string architecture in option.Architectures)
        foreach (string desktop in option.DesktopEnvironments)
        {
            OfficialImageSource source = OfficialImageCatalog.Resolve(new OperatingSystemChoice(
                option.Name,
                version,
                architecture,
                "English (installer-time choice)",
                desktop));

            Assert(source.ImageUri.Scheme == Uri.UriSchemeHttps, $"{option.Name} image is not HTTPS.");
            Assert(source.ManifestUri.Scheme == Uri.UriSchemeHttps, $"{option.Name} manifest is not HTTPS.");
            Assert(source.SignatureUri.Scheme == Uri.UriSchemeHttps, $"{option.Name} signature is not HTTPS.");
            Assert(source.TrustedFingerprints.Count > 0, $"{option.Name} has no pinned signing key.");
            Assert(source.ImageFileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase),
                $"{option.Name} did not resolve an ISO.");
        }
    }

    OfficialImageSource tumbleweed = OfficialImageCatalog.Resolve(new OperatingSystemChoice(
        "openSUSE",
        "Tumbleweed",
        "x86_64",
        "English (installer-time choice)",
        "KDE Plasma"));
    Assert(
        tumbleweed.ImageUri.AbsolutePath.EndsWith("openSUSE-Tumbleweed-DVD-x86_64-Current.iso", StringComparison.Ordinal),
        "Tumbleweed should download from the publisher's current-image alias.");
    Assert(
        tumbleweed.ImageFileName == "openSUSE-Tumbleweed-DVD-x86_64-Snapshot20261212-Media.iso",
        "Tumbleweed should match the signed manifest's snapshot filename.");
}

static void WindowsRouteRequiresConfirmation()
{
    AssertThrows<InvalidOperationException>(() => WindowsRecoveryLauncher.OpenRecoverySettings(userConfirmed: false));
}

static void ParsesPublishedHashes()
{
    string sha256 = new('a', 64);
    byte[] sha256Manifest = Encoding.UTF8.GetBytes($"{sha256} *image.iso\r\n");
    string actual256 = ChecksumManifest.ParseExpectedHash(
        sha256Manifest,
        "image.iso",
        HashAlgorithmName.SHA256);
    Assert(actual256 == sha256.ToUpperInvariant(), "SHA-256 did not parse correctly.");

    string sha512 = new('b', 128);
    byte[] sha512Manifest = Encoding.UTF8.GetBytes($"{sha512}  image.iso\n");
    string actual512 = ChecksumManifest.ParseExpectedHash(
        sha512Manifest,
        "image.iso",
        HashAlgorithmName.SHA512);
    Assert(actual512 == sha512.ToUpperInvariant(), "SHA-512 did not parse correctly.");
}

static void ParsesFedoraChecksum()
{
    string digest = new('c', 64);
    byte[] manifest = Encoding.UTF8.GetBytes(
        $"# Fedora image\nSHA256 (Fedora-Workstation-Live.iso) = {digest}\n");
    string actual = ChecksumManifest.ParseExpectedHash(
        manifest,
        "Fedora-Workstation-Live.iso",
        HashAlgorithmName.SHA256);
    Assert(actual == digest.ToUpperInvariant(), "Fedora SHA-256 entry did not parse correctly.");
    AssertThrows<InvalidDataException>(() =>
        ChecksumManifest.Parse(manifest, "another-image.iso", HashAlgorithmName.SHA256));
}

static void RejectsPathLikeNames()
{
    byte[] manifest = Encoding.UTF8.GetBytes($"{new string('a', 64)}  ../image.iso\n");
    AssertThrows<InvalidDataException>(() =>
        ChecksumManifest.Parse(manifest, "image.iso", HashAlgorithmName.SHA256));
}

static void VerifiesPinnedManifestSignature()
{
    byte[] payload = Encoding.UTF8.GetBytes($"{new string('a', 64)} *image.iso\n");
    (byte[] publicKey, byte[] signature, string fingerprint) = CreateSignedManifest(payload);

    byte[] verified = OpenPgpManifestVerifier.Verify(
        payload,
        signature,
        [publicKey],
        new HashSet<string>([fingerprint], StringComparer.OrdinalIgnoreCase),
        clearSigned: false);
    Assert(verified.SequenceEqual(payload), "Verified manifest payload changed.");
}

static void RejectsUntrustedOrTamperedManifest()
{
    byte[] payload = Encoding.UTF8.GetBytes($"{new string('a', 64)} *image.iso\n");
    (byte[] publicKey, byte[] signature, string fingerprint) = CreateSignedManifest(payload);
    byte[] tamperedPayload = Encoding.UTF8.GetBytes($"{new string('b', 64)} *image.iso\n");

    AssertThrows<CryptographicException>(() =>
        OpenPgpManifestVerifier.Verify(
            tamperedPayload,
            signature,
            [publicKey],
            new HashSet<string>([fingerprint], StringComparer.OrdinalIgnoreCase),
            clearSigned: false));
    AssertThrows<CryptographicException>(() =>
        OpenPgpManifestVerifier.Verify(
            payload,
            signature,
            [publicKey],
            new HashSet<string>(["0000000000000000000000000000000000000000"], StringComparer.OrdinalIgnoreCase),
            clearSigned: false));
}

static (byte[] PublicKey, byte[] Signature, string Fingerprint) CreateSignedManifest(byte[] payload)
{
    var keyGenerator = new RsaKeyPairGenerator();
    keyGenerator.Init(new RsaKeyGenerationParameters(
        BigInteger.ValueOf(65537),
        new SecureRandom(),
        2048,
        12));
    AsymmetricCipherKeyPair keyPair = keyGenerator.GenerateKeyPair();
    var pgpKeyPair = new PgpKeyPair(PublicKeyAlgorithmTag.RsaSign, keyPair, DateTime.UtcNow);
    var keyRingGenerator = new PgpKeyRingGenerator(
        PgpSignature.PositiveCertification,
        pgpKeyPair,
        "test@example.invalid",
        SymmetricKeyAlgorithmTag.Aes256,
        Array.Empty<char>(),
        true,
        null,
        null,
        new SecureRandom());

    var signatureGenerator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaSign, HashAlgorithmTag.Sha256);
    signatureGenerator.InitSign(PgpSignature.BinaryDocument, pgpKeyPair.PrivateKey);
    signatureGenerator.Update(payload, 0, payload.Length);

    using var keyOutput = new MemoryStream();
    keyRingGenerator.GeneratePublicKeyRing().Encode(keyOutput);
    string fingerprint = Convert.ToHexString(pgpKeyPair.PublicKey.GetFingerprint());
    return (keyOutput.ToArray(), signatureGenerator.Generate().GetEncoded(), fingerprint);
}

static async Task<int> VerifyLiveMetadataAsync()
{
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };
    var cache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    int failures = 0;
    foreach (DistributionOption option in DistributionCatalog.Options.Where(option => !option.IsWindows))
    {
        foreach (string version in option.Versions)
        foreach (string architecture in option.Architectures)
        {
            string desktop = option.DesktopEnvironments[0];
            OfficialImageSource source = OfficialImageCatalog.Resolve(new OperatingSystemChoice(
                option.Name,
                version,
                architecture,
                "English (installer-time choice)",
                desktop));
            try
            {
                byte[] manifest = await Fetch(source.ManifestUri);
                byte[] signature = source.SignatureUri == source.ManifestUri
                    ? manifest
                    : await Fetch(source.SignatureUri);
                var keys = new List<byte[]>();
                foreach (Uri keyUri in source.PublicKeyUris)
                {
                    keys.Add(await Fetch(keyUri));
                }

                byte[] signedPayload = OpenPgpManifestVerifier.Verify(
                    manifest,
                    signature,
                    keys,
                    source.TrustedFingerprints,
                    source.SignatureFormat == ManifestSignatureFormat.ClearSigned);
                _ = ChecksumManifest.Parse(signedPayload, source.ImageFileName, source.ImageHashAlgorithm);
                Console.WriteLine($"PASS LIVE {source.Distribution} {version} {architecture} {desktop}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine(
                    $"FAIL LIVE {source.Distribution} {version} {architecture}: {exception.Message}");
            }
        }
    }

    return failures == 0 ? 0 : 1;

    async Task<byte[]> Fetch(Uri uri)
    {
        if (cache.TryGetValue(uri.AbsoluteUri, out byte[]? value))
        {
            return value;
        }

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
        }
        catch (HttpRequestException exception)
        {
            throw new HttpRequestException(
                $"Could not retrieve publisher metadata from {uri}: {exception.InnerException?.Message ?? exception.Message}",
                exception);
        }

        using (response)
        {
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException("A publisher metadata redirect left HTTPS.");
            }

            if (response.Content.Headers.ContentLength is > 2 * 1024 * 1024)
            {
                throw new InvalidDataException("A publisher metadata response exceeded the size limit.");
            }

            await using Stream input = await response.Content.ReadAsStreamAsync();
            using var output = new MemoryStream();
            byte[] buffer = new byte[8192];
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                if (output.Length + read > 2 * 1024 * 1024)
                {
                    throw new InvalidDataException("A publisher metadata response exceeded the size limit.");
                }

                output.Write(buffer, 0, read);
            }

            value = output.ToArray();
            cache.Add(uri.AbsoluteUri, value);
            return value;
        }
    }
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static void AssertThrows<TException>(Action action) where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}
