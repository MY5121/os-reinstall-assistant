using OsReinstallAssistant.Models;

namespace OsReinstallAssistant.Services;

public static class DistributionCatalog
{
    public static readonly IReadOnlyList<DistributionOption> Options =
    [
        new(
            "Windows 11",
            ["Cloud rebuild (Windows Recovery)"],
            ["This PC"],
            ["Current Windows edition"],
            "https://support.microsoft.com/en-gb/windows/experience/backup-recovery/cloud-rebuild",
            IsWindows: true),
        new(
            "Ubuntu Desktop",
            ["26.04 LTS", "26.10", "24.04 LTS"],
            ["x86_64"],
            ["GNOME (included in image)"],
            "https://releases.ubuntu.com/"),
        new(
            "Linux Mint",
            ["22.3"],
            ["x86_64"],
            ["Cinnamon", "MATE", "Xfce"],
            "https://www.linuxmint.com/download.php"),
        new(
            "Fedora Workstation",
            ["45"],
            ["x86_64", "ARM64"],
            ["GNOME Workstation (included in image)"],
            "https://fedoraproject.org/workstation/download"),
        new(
            "Debian",
            ["13.8 (stable)"],
            ["x86_64"],
            ["GNOME", "KDE Plasma", "Cinnamon", "LXDE", "LXQt", "MATE", "Xfce"],
            "https://cdimage.debian.org/debian-cd/current-live/amd64/iso-hybrid/"),
        new(
            "openSUSE",
            ["Leap 16.1", "Tumbleweed"],
            ["x86_64"],
            ["KDE Plasma", "GNOME"],
            "https://get.opensuse.org/")];

    public static DistributionOption Get(string name) =>
        Options.FirstOrDefault(option => option.Name == name)
        ?? throw new ArgumentOutOfRangeException(nameof(name), "Unsupported operating system.");
}
