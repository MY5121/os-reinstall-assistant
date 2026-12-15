using System.Diagnostics;

namespace OsReinstallAssistant.Services;

public static class WindowsRecoveryLauncher
{
    public static void OpenRecoverySettings(bool userConfirmed)
    {
        if (!userConfirmed)
        {
            throw new InvalidOperationException("Windows Recovery requires an explicit user confirmation.");
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Recovery is only available on Windows.");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "ms-settings:recovery",
            UseShellExecute = true
        });
    }
}
