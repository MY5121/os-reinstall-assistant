using System.Net;
using System.Net.Http;
using System.IO;
using System.Security.Cryptography;
using OsReinstallAssistant.Models;

namespace OsReinstallAssistant.Services;

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Percentage => TotalBytes is > 0 ? Math.Min(100, BytesReceived * 100d / TotalBytes.Value) : null;
}

public sealed record PreparedImageResult(string Path, string Algorithm, string Digest);

public sealed class ImagePreparationService
{
    private const int MetadataLimitBytes = 2 * 1024 * 1024;
    private const long MaximumImageBytes = 16L * 1024 * 1024 * 1024;
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ApprovedSourceHosts =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["Ubuntu Desktop"] = Hosts("releases.ubuntu.com", "keyserver.ubuntu.com"),
            ["Linux Mint"] = Hosts("mirrors.kernel.org", "mirrors.edge.kernel.org", "keys.openpgp.org"),
            ["Fedora Workstation"] = Hosts("download.fedoraproject.org", "dl.fedoraproject.org", "fedoraproject.org"),
            ["Debian"] = Hosts("cdimage.debian.org", "keys.openpgp.org"),
            ["openSUSE"] = Hosts("download.opensuse.org", "keys.openpgp.org")
        };
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public async Task<PreparedImageResult> PrepareAsync(
        OfficialImageSource source,
        string destinationPath,
        IProgress<DownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        string fullDestination = Path.GetFullPath(destinationPath);
        string? directory = Path.GetDirectoryName(fullDestination);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException("请选择一个已存在的文件夹用于保存镜像。");
        }

        IReadOnlySet<string> approvedHosts = ValidateSource(source);
        bool allowPublisherSelectedMirrors =
            source.Distribution is "Linux Mint" or "Fedora Workstation" or "openSUSE";
        byte[] manifest = await DownloadBoundedAsync(
            source.ManifestUri,
            approvedHosts,
            allowPublisherSelectedMirrors,
            cancellationToken);
        byte[] signature = source.SignatureUri == source.ManifestUri
            ? manifest
            : await DownloadBoundedAsync(
                source.SignatureUri,
                approvedHosts,
                allowPublisherSelectedMirrors,
                cancellationToken);

        var publicKeyData = new List<byte[]>();
        foreach (Uri publicKeyUri in source.PublicKeyUris)
        {
            publicKeyData.Add(await DownloadBoundedAsync(
                publicKeyUri,
                approvedHosts,
                false,
                cancellationToken));
        }

        byte[] authenticatedManifest = OpenPgpManifestVerifier.Verify(
            manifest,
            signature,
            publicKeyData,
            source.TrustedFingerprints,
            source.SignatureFormat == ManifestSignatureFormat.ClearSigned);
        ChecksumManifest checksum = ChecksumManifest.Parse(
            authenticatedManifest,
            source.ImageFileName,
            source.ImageHashAlgorithm);

        string temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullDestination)}.{Guid.NewGuid():N}.partial");
        try
        {
            string digest = await DownloadImageAsync(
                source.ImageUri,
                approvedHosts,
                source.Distribution is "Linux Mint" or "Fedora Workstation" or "openSUSE",
                temporaryPath,
                checksum.ExpectedDigest,
                source.ImageHashAlgorithm,
                progress,
                cancellationToken);
            File.Move(temporaryPath, fullDestination, overwrite: true);
            return new PreparedImageResult(
                fullDestination,
                source.ImageHashAlgorithm.Name ?? "unknown",
                digest);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static IReadOnlySet<string> ValidateSource(OfficialImageSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!ApprovedSourceHosts.TryGetValue(source.Distribution, out IReadOnlySet<string>? approvedHosts))
        {
            throw new InvalidOperationException("此发行版没有已批准的官方下载路径。");
        }

        foreach (Uri uri in new[] { source.ImageUri, source.ManifestUri, source.SignatureUri }.Concat(source.PublicKeyUris))
        {
            if (!uri.IsAbsoluteUri ||
                uri.Scheme != Uri.UriSchemeHttps ||
                uri.Port != 443 ||
                !approvedHosts.Contains(uri.Host))
            {
                throw new InvalidOperationException(
                    $"配置的 {source.Distribution} 来源不在已批准的 HTTPS 发行商或密钥主机范围内。");
            }
        }

        if (source.TrustedFingerprints.Count == 0)
        {
            throw new InvalidOperationException("此镜像未配置受信任的发行商签名密钥。");
        }

        return approvedHosts;
    }

    private static async Task<byte[]> DownloadBoundedAsync(
        Uri uri,
        IReadOnlySet<string> approvedHosts,
        bool allowPublisherSelectedMirror,
        CancellationToken cancellationToken)
    {
        using var metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        metadataTimeout.CancelAfter(TimeSpan.FromSeconds(30));
        using HttpResponseMessage response = await SendFollowingHttpsRedirectsAsync(
            uri,
            approvedHosts,
            allowPublisherSelectedMirror,
            metadataTimeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MetadataLimitBytes)
        {
            throw new InvalidDataException("发行商元数据文件超过安全限制。");
        }

        await using Stream input = await response.Content.ReadAsStreamAsync(metadataTimeout.Token);
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, metadataTimeout.Token)) > 0)
        {
            if (output.Length + read > MetadataLimitBytes)
            {
                throw new InvalidDataException("发行商元数据文件超过安全限制。");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private static async Task<string> DownloadImageAsync(
        Uri uri,
        IReadOnlySet<string> approvedHosts,
        bool allowPublisherSelectedMirror,
        string temporaryPath,
        byte[] expectedDigest,
        HashAlgorithmName algorithm,
        IProgress<DownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendFollowingHttpsRedirectsAsync(
            uri,
            approvedHosts,
            allowPublisherSelectedMirror,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        long? totalBytes = response.Content.Headers.ContentLength;
        if (totalBytes is > MaximumImageBytes)
        {
            throw new InvalidDataException("所选下载超过支持的 16 GiB 安全限制。");
        }

        CheckAvailableSpace(temporaryPath, totalBytes);

        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(
            temporaryPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using IncrementalHash hash = IncrementalHash.CreateHash(algorithm);
        byte[] buffer = new byte[1024 * 1024];
        long bytesReceived = 0;
        int read;

        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (bytesReceived + read > MaximumImageBytes)
            {
                throw new InvalidDataException("所选下载超过支持的 16 GiB 安全限制。");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            hash.AppendData(buffer, 0, read);
            bytesReceived += read;
            progress.Report(new DownloadProgress(bytesReceived, totalBytes));
        }

        await output.FlushAsync(cancellationToken);
        byte[] actualDigest = hash.GetHashAndReset();
        if (!CryptographicOperations.FixedTimeEquals(actualDigest, expectedDigest))
        {
            throw new CryptographicException(
                "下载的镜像与已验证发行商清单中的摘要不一致。不完整文件已清理。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Convert.ToHexString(actualDigest);
    }

    private static void CheckAvailableSpace(string temporaryPath, long? totalBytes)
    {
        if (totalBytes is not > 0)
        {
            return;
        }

        string? root = Path.GetPathRoot(temporaryPath);
        if (string.IsNullOrEmpty(root))
        {
            throw new IOException("无法确定下载目标位置的可用空间。");
        }

        var drive = new DriveInfo(root);
        if (drive.IsReady && drive.AvailableFreeSpace < totalBytes.Value)
        {
            throw new IOException(
                $"可用磁盘空间不足。镜像大小为 {totalBytes.Value / (1024d * 1024 * 1024):0.0} GiB。");
        }
    }

    private static async Task<HttpResponseMessage> SendFollowingHttpsRedirectsAsync(
        Uri initialUri,
        IReadOnlySet<string> approvedHosts,
        bool allowPublisherSelectedMirror,
        CancellationToken cancellationToken)
    {
        Uri current = initialUri;
        bool redirectedToPublisherMirror = false;
        for (int redirectCount = 0; redirectCount <= 5; redirectCount++)
        {
            bool approvedPublisherHost = approvedHosts.Contains(current.Host);
            if (current.Scheme != Uri.UriSchemeHttps ||
                current.Port != 443 ||
                (!approvedPublisherHost && !redirectedToPublisherMirror))
            {
                throw new InvalidOperationException(
                    "发行商下载重定向到了未记录的 HTTPS 来源或未批准的主机。");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd("OS-Reinstall-Assistant/1.0");
            HttpResponseMessage response = await Client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            Uri? location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new HttpRequestException("发行商重定向响应未包含目标地址。");
            }

            Uri next = location.IsAbsoluteUri ? location : new Uri(current, location);
            if (next.Scheme != Uri.UriSchemeHttps || next.Port != 443)
            {
                throw new InvalidOperationException("发行商下载尝试跳出 HTTPS。");
            }

            if (!approvedHosts.Contains(next.Host))
            {
                if (!allowPublisherSelectedMirror || redirectedToPublisherMirror)
                {
                    throw new InvalidOperationException(
                        "发行商下载重定向到了未记录的 HTTPS 来源或未批准的主机。");
                }

                redirectedToPublisherMirror = true;
            }

            current = next;
        }

        throw new HttpRequestException("官方下载来源重定向次数过多。");
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently or
            HttpStatusCode.Redirect or
            HttpStatusCode.SeeOther or
            HttpStatusCode.TemporaryRedirect or
            HttpStatusCode.PermanentRedirect;

    private static IReadOnlySet<string> Hosts(params string[] values) =>
        new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
}
