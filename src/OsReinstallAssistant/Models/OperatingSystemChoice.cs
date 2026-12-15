namespace OsReinstallAssistant.Models;

public sealed record OperatingSystemChoice(
    string Name,
    string Version,
    string Architecture,
    string Language,
    string DesktopEnvironment);

public sealed record DistributionOption(
    string Name,
    IReadOnlyList<string> Versions,
    IReadOnlyList<string> Architectures,
    IReadOnlyList<string> DesktopEnvironments,
    string DownloadPage,
    bool IsWindows = false);
