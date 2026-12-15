using System.Security.Cryptography;
using System.IO;
using System.Text;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;

namespace OsReinstallAssistant.Services;

public static class OpenPgpManifestVerifier
{
    private sealed record TrustedPublicKey(PgpPublicKey Key, PgpPublicKey MasterKey, bool HasValidBinding);

    public static byte[] Verify(
        byte[] manifestBytes,
        byte[] signatureBytes,
        IReadOnlyList<byte[]> publicKeyData,
        IReadOnlySet<string> trustedFingerprints,
        bool clearSigned)
    {
        ArgumentNullException.ThrowIfNull(manifestBytes);
        ArgumentNullException.ThrowIfNull(signatureBytes);
        ArgumentNullException.ThrowIfNull(publicKeyData);
        ArgumentNullException.ThrowIfNull(trustedFingerprints);

        byte[] payload = clearSigned ? ExtractClearSignedPayload(manifestBytes) : manifestBytes;
        IReadOnlyList<PgpSignature> signatures = ReadSignatures(
            clearSigned ? ExtractSignatureBlock(manifestBytes) : signatureBytes);
        IReadOnlyList<TrustedPublicKey> publicKeys = ReadPublicKeys(publicKeyData);

        foreach (PgpSignature signature in signatures)
        {
            bool supportedSignatureType = clearSigned
                ? signature.SignatureType == PgpSignature.CanonicalTextDocument
                : signature.SignatureType is PgpSignature.BinaryDocument or PgpSignature.CanonicalTextDocument;
            if (!supportedSignatureType || !IsStrongSignatureHash(signature.HashAlgorithm))
            {
                continue;
            }

            foreach (TrustedPublicKey candidate in publicKeys)
            {
                PgpPublicKey publicKey = candidate.Key;
                if (!candidate.HasValidBinding ||
                    !trustedFingerprints.Contains(Convert.ToHexString(candidate.MasterKey.GetFingerprint())) ||
                    publicKey.KeyId != signature.KeyId ||
                    candidate.MasterKey.HasRevocation() ||
                    publicKey.HasRevocation() ||
                    !SignatureWithinKeyValidity(candidate.MasterKey, signature) ||
                    !SignatureWithinKeyValidity(publicKey, signature))
                {
                    continue;
                }

                signature.InitVerify(publicKey);
                signature.Update(payload, 0, payload.Length);
                if (signature.Verify())
                {
                    return payload;
                }
            }
        }

        throw new CryptographicException(
            "The checksum signature is invalid or was not made by a currently trusted distribution key.");
    }

    private static IReadOnlyList<TrustedPublicKey> ReadPublicKeys(IReadOnlyList<byte[]> publicKeyData)
    {
        var keys = new List<TrustedPublicKey>();
        foreach (byte[] keyData in publicKeyData)
        {
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(keyData, writable: false));
            var bundle = new PgpPublicKeyRingBundle(input);
            foreach (PgpPublicKeyRing ring in bundle.GetKeyRings())
            {
                PgpPublicKey masterKey = ring.GetPublicKey();
                foreach (PgpPublicKey key in ring.GetPublicKeys())
                {
                    bool isMasterKey = key.KeyId == masterKey.KeyId;
                    keys.Add(new TrustedPublicKey(
                        key,
                        masterKey,
                        isMasterKey || HasValidSubkeyBinding(masterKey, key)));
                }
            }
        }

        return keys;
    }

    private static bool HasValidSubkeyBinding(PgpPublicKey masterKey, PgpPublicKey subkey)
    {
        foreach (PgpSignature binding in subkey.GetKeySignatures())
        {
            if (binding.SignatureType != PgpSignature.SubkeyBinding ||
                binding.KeyId != masterKey.KeyId ||
                !IsStrongSignatureHash(binding.HashAlgorithm))
            {
                continue;
            }

            binding.InitVerify(masterKey);
            if (binding.VerifyCertification(masterKey, subkey))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<PgpSignature> ReadSignatures(byte[] signatureData)
    {
        using var input = PgpUtilities.GetDecoderStream(new MemoryStream(signatureData, writable: false));
        var factory = new PgpObjectFactory(input);
        PgpObject? item = factory.NextPgpObject();

        while (item is PgpCompressedData compressed)
        {
            using Stream decompressed = compressed.GetDataStream();
            factory = new PgpObjectFactory(decompressed);
            item = factory.NextPgpObject();
        }

        if (item is not PgpSignatureList signatureList)
        {
            throw new InvalidDataException("The publisher signature file is not a supported OpenPGP signature.");
        }

        var signatures = new List<PgpSignature>(signatureList.Count);
        for (int index = 0; index < signatureList.Count; index++)
        {
            signatures.Add(signatureList[index]);
        }

        return signatures;
    }

    private static byte[] ExtractClearSignedPayload(byte[] manifestBytes)
    {
        string signedText = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            .GetString(manifestBytes);
        string normalized = signedText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        if (lines.Length < 4 || lines[0] != "-----BEGIN PGP SIGNED MESSAGE-----")
        {
            throw new InvalidDataException("The publisher checksum is not an OpenPGP clear-signed manifest.");
        }

        int bodyStart = Array.FindIndex(lines, 1, line => line.Length == 0);
        int signatureStart = Array.FindIndex(lines, 1, line => line == "-----BEGIN PGP SIGNATURE-----");
        if (bodyStart < 0 || signatureStart <= bodyStart)
        {
            throw new InvalidDataException("The publisher clear-signed manifest is malformed.");
        }

        var bodyLines = lines.Skip(bodyStart + 1).Take(signatureStart - bodyStart - 1).ToList();
        if (bodyLines.Count > 0 && bodyLines[^1].Length == 0)
        {
            bodyLines.RemoveAt(bodyLines.Count - 1);
        }

        for (int index = 0; index < bodyLines.Count; index++)
        {
            string line = bodyLines[index];
            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                line = line[2..];
            }

            bodyLines[index] = line.TrimEnd(' ', '\t');
        }

        return Encoding.UTF8.GetBytes(string.Join("\r\n", bodyLines));
    }

    private static byte[] ExtractSignatureBlock(byte[] clearSignedBytes)
    {
        string signedText = Encoding.UTF8.GetString(clearSignedBytes);
        int signatureStart = signedText.IndexOf("-----BEGIN PGP SIGNATURE-----", StringComparison.Ordinal);
        if (signatureStart < 0)
        {
            throw new InvalidDataException("The publisher clear-signed manifest has no signature block.");
        }

        return Encoding.UTF8.GetBytes(signedText[signatureStart..]);
    }

    private static bool IsStrongSignatureHash(HashAlgorithmTag hashAlgorithm) =>
        hashAlgorithm is HashAlgorithmTag.Sha256 or HashAlgorithmTag.Sha384 or HashAlgorithmTag.Sha512;

    private static bool SignatureWithinKeyValidity(PgpPublicKey publicKey, PgpSignature signature)
    {
        if (signature.CreationTime < publicKey.CreationTime ||
            signature.CreationTime > DateTime.UtcNow.AddMinutes(5))
        {
            return false;
        }

        long validitySeconds = publicKey.GetValidSeconds();
        if (validitySeconds <= 0)
        {
            return true;
        }

        return signature.CreationTime <= publicKey.CreationTime.AddSeconds(validitySeconds);
    }
}
