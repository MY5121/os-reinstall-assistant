using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OsReinstallAssistant.Services;

public sealed record ChecksumManifest(byte[] SignedPayload, byte[] ExpectedDigest)
{
    public static ChecksumManifest Parse(
        byte[] manifestBytes,
        string expectedFileName,
        HashAlgorithmName algorithm)
    {
        int digestLength = algorithm == HashAlgorithmName.SHA256 ? 64 :
            algorithm == HashAlgorithmName.SHA512 ? 128 :
            throw new ArgumentOutOfRangeException(nameof(algorithm), "Only SHA-256 and SHA-512 checksums are accepted.");

        string manifest = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            .GetString(manifestBytes);
        foreach (string rawLine in manifest.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            Match fedoraEntry = Regex.Match(
                line,
                @"\A(?<algorithm>SHA256|SHA512)\s+\((?<file>[^)]+)\)\s+=\s+(?<digest>[0-9a-fA-F]+)\z",
                RegexOptions.CultureInvariant);
            if (fedoraEntry.Success &&
                string.Equals(fedoraEntry.Groups["algorithm"].Value, algorithm.Name, StringComparison.Ordinal) &&
                string.Equals(fedoraEntry.Groups["file"].Value, expectedFileName, StringComparison.Ordinal) &&
                fedoraEntry.Groups["digest"].Value.Length == digestLength)
            {
                return new ChecksumManifest(manifestBytes, Convert.FromHexString(fedoraEntry.Groups["digest"].Value));
            }

            int separator = line.IndexOfAny([' ', '\t']);
            if (separator <= 0)
            {
                continue;
            }

            string digest = line[..separator];
            if (digest.Length != digestLength || !IsHex(digest))
            {
                continue;
            }

            string listedFileName = line[(separator + 1)..].Trim();
            if (listedFileName.StartsWith('*'))
            {
                listedFileName = listedFileName[1..];
            }

            if (string.Equals(listedFileName, expectedFileName, StringComparison.Ordinal))
            {
                return new ChecksumManifest(manifestBytes, Convert.FromHexString(digest));
            }
        }

        throw new InvalidDataException(
            $"The signed checksum manifest does not contain the expected image '{expectedFileName}'.");
    }

    public static string ParseExpectedHash(byte[] manifestBytes, string expectedFileName, HashAlgorithmName algorithm) =>
        Convert.ToHexString(Parse(manifestBytes, expectedFileName, algorithm).ExpectedDigest);

    private static bool IsHex(string value) => Regex.IsMatch(value, @"\A[0-9a-fA-F]+\z", RegexOptions.CultureInvariant);
}
