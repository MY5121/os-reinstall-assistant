using System.Diagnostics;

namespace OsReinstallAssistant.Services;

public static class WindowsRecoveryLauncher
{
    public static void OpenRecoverySettings(bool userConfirmed)
    {
        if (!userConfirmed)
        {
            throw new InvalidOperationException("进入 Windows 恢复必须由用户明确确认。");
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows 恢复仅可在 Windows 上使用。");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "ms-settings:recovery",
            UseShellExecute = true
        });
    }
}
