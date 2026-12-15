using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OsReinstallAssistant.Models;
using OsReinstallAssistant.Services;

namespace OsReinstallAssistant;

public partial class MainWindow : Window
{
    private CancellationTokenSource? _downloadCancellation;
    private bool _initializing;
    private bool _closeAfterCancellation;

    public MainWindow()
    {
        InitializeComponent();
        _initializing = true;
        OperatingSystemBox.ItemsSource = DistributionCatalog.Options;
        OperatingSystemBox.DisplayMemberPath = nameof(DistributionOption.Name);
        OperatingSystemBox.SelectedItem = DistributionCatalog.Options[0];
        LanguageBox.SelectedIndex = 0;
        _initializing = false;
        UpdateSelections();
        AppendStatus("已就绪。本应用不会安装操作系统，也不会修改磁盘或启动设置。");
    }

    private DistributionOption SelectedDistribution =>
        OperatingSystemBox.SelectedItem as DistributionOption
        ?? throw new InvalidOperationException("请选择一个操作系统。");

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initializing && IsLoaded)
        {
            UpdateSelections();
        }
    }

    private void UpdateSelections()
    {
        if (OperatingSystemBox.SelectedItem is not DistributionOption selected)
        {
            return;
        }

        _initializing = true;
        SetSelection(VersionBox, selected.Versions);
        SetSelection(ArchitectureBox, selected.Architectures);
        SetSelection(DesktopBox, selected.DesktopEnvironments);
        _initializing = false;

        bool windows = selected.IsWindows;
        VersionBox.IsEnabled = !windows;
        ArchitectureBox.IsEnabled = !windows;
        DesktopBox.IsEnabled = !windows;
        LanguageBox.IsEnabled = !windows;

        SourceButton.Content = windows ? "打开 Microsoft 恢复指南" : "打开官方下载页面";
        PrimaryButton.Content = windows ? "检查 Windows 恢复方式" : "下载并验证";

        if (windows)
        {
            BoundaryTitle.Text = "Windows 恢复可能具有破坏性";
            BoundaryText.Text =
                "Microsoft 云端重置仅适用于受支持的 Windows 11 系统，并会删除文件、账户、应用和设置。请先备份。确认后，本应用只打开 Windows 恢复设置；您仍须在 Windows 中查看 Microsoft 的恢复选项，并单独确认实际重装。";
        }
        else
        {
            BoundaryTitle.Text = "Linux 安装未自动执行";
            BoundaryText.Text =
                "本应用会下载并验证官方镜像，但下载的 ISO 本身不能重装正在运行的系统。镜像通常有数 GiB，需要足够的磁盘空间。您需要另行启动安装程序或恢复环境。本应用不会写入 USB、修改启动设置、重新分区、擦除磁盘或自动重启。";
        }
    }

    private static void SetSelection(ComboBox comboBox, IReadOnlyList<string> values)
    {
        string? previous = (comboBox.SelectedItem as string);
        comboBox.ItemsSource = values;
        comboBox.SelectedItem = previous is not null && values.Contains(previous)
            ? previous
            : values.FirstOrDefault();
    }

    private void AppendStatus(string message)
    {
        StatusBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        StatusBox.ScrollToEnd();
    }

    private void OpenSourceClicked(object sender, RoutedEventArgs e)
    {
        OpenOfficialSource();
    }

    private void OpenOfficialSource()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = SelectedDistribution.DownloadPage,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            AppendStatus($"无法打开官方下载页面：{exception.Message}");
        }
    }

    private async void PrimaryClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedDistribution.IsWindows)
        {
            LaunchWindowsRecoveryAfterConfirmation();
            return;
        }

        try
        {
            OperatingSystemChoice choice = ReadSelection();
            OfficialImageSource source = OfficialImageCatalog.Resolve(choice);
            string downloadsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
            string initialDirectory = Directory.Exists(downloadsDirectory)
                ? downloadsDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var dialog = new SaveFileDialog
            {
                Title = "保存官方操作系统镜像",
                FileName = source.ImageFileName,
                DefaultExt = ".iso",
                AddExtension = true,
                Filter = "ISO 镜像 (*.iso)|*.iso",
                InitialDirectory = initialDirectory,
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                AppendStatus("下载尚未开始，操作已取消。");
                return;
            }

            if (!string.Equals(Path.GetExtension(dialog.FileName), ".iso", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("请选择以 .iso 结尾的保存位置。");
            }

            _downloadCancellation = new CancellationTokenSource();
            SetBusy(true);
            ProgressBar.Value = 0;
            ProgressText.Text = "正在验证发行商签名的校验清单…";
            AppendStatus(
                $"正在准备 {source.Distribution} {source.Version}，架构：{source.Architecture}，桌面：{source.DesktopEnvironment}；语言偏好：{choice.Language}。" +
                "语言和桌面偏好将在安装程序中应用。");

            var progress = new Progress<DownloadProgress>(UpdateDownloadProgress);
            var service = new ImagePreparationService();
            PreparedImageResult result = await service.PrepareAsync(
                source,
                dialog.FileName,
                progress,
                _downloadCancellation.Token);

            ProgressBar.Value = 100;
            ProgressText.Text = "发行商签名与镜像摘要已验证。";
            AppendStatus(
                $"已验证并保存到 {result.Path}。{result.Algorithm}：{result.Digest}。此操作只准备镜像，不会安装操作系统。");
            MessageBox.Show(
                $"发行商签名和 {result.Algorithm} 镜像摘要已验证。\n\n" +
                $"保存位置：{result.Path}\n\n" +
                $"语言偏好：{choice.Language}\n\n" +
                "镜像现已准备完成，但仍需另行启动安装程序或恢复环境。",
                "镜像已验证",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException) when (_downloadCancellation?.IsCancellationRequested == true)
        {
            ProgressText.Text = "下载已取消。未完整数据已清理。";
            AppendStatus("下载已取消。不完整的镜像已清理。");
        }
        catch (Exception exception)
        {
            ProgressText.Text = "准备失败。镜像未标记为已验证。";
            AppendStatus($"准备失败，未生成已验证镜像：{exception.Message}");
            MessageBox.Show(
                $"镜像未标记为已验证。\n\n{exception.Message}",
                "下载或验证失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _downloadCancellation?.Dispose();
            _downloadCancellation = null;
            SetBusy(false);
            if (_closeAfterCancellation)
            {
                Close();
            }
        }
    }

    private OperatingSystemChoice ReadSelection()
    {
        string version = VersionBox.SelectedItem as string
            ?? throw new InvalidOperationException("请选择发行版本。");
        string architecture = ArchitectureBox.SelectedItem as string
            ?? throw new InvalidOperationException("请选择架构。");
        string desktop = DesktopBox.SelectedItem as string
            ?? throw new InvalidOperationException("请选择桌面环境。");
        string language = (LanguageBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
            ?? throw new InvalidOperationException("请选择语言偏好。");

        return new OperatingSystemChoice(
            SelectedDistribution.Name,
            version,
            architecture,
            language,
            desktop);
    }

    private void UpdateDownloadProgress(DownloadProgress progress)
    {
        if (progress.Percentage is double percentage)
        {
            ProgressBar.Value = percentage;
            ProgressText.Text =
                $"{progress.BytesReceived / (1024d * 1024 * 1024):0.00} / " +
                $"{progress.TotalBytes!.Value / (1024d * 1024 * 1024):0.00} GiB";
        }
        else
        {
            ProgressText.Text = $"已下载 {progress.BytesReceived / (1024d * 1024 * 1024):0.00} GiB";
        }
    }

    private void SetBusy(bool busy)
    {
        OperatingSystemBox.IsEnabled = !busy;
        VersionBox.IsEnabled = !busy && !SelectedDistribution.IsWindows;
        ArchitectureBox.IsEnabled = !busy && !SelectedDistribution.IsWindows;
        DesktopBox.IsEnabled = !busy && !SelectedDistribution.IsWindows;
        LanguageBox.IsEnabled = !busy && !SelectedDistribution.IsWindows;
        SourceButton.IsEnabled = !busy;
        PrimaryButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
    }

    private void LaunchWindowsRecoveryAfterConfirmation()
    {
        MessageBoxResult answer = MessageBox.Show(
            "Windows 云端重置会删除个人文件、账户、应用和设置。请先备份重要数据，并保持电脑接通电源和网络连接。本应用只会打开“设置 > 系统 > 恢复”，您仍须在 Windows 中查看 Microsoft 的恢复选项并单独确认实际重装。是否继续？",
            "确认进入 Windows 恢复",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            AppendStatus("已取消进入 Windows 恢复。未对系统做任何更改。");
            return;
        }

        try
        {
            WindowsRecoveryLauncher.OpenRecoverySettings(userConfirmed: true);
            AppendStatus("已打开 Windows 恢复设置。尚未启动任何系统操作。");
        }
        catch (Exception exception)
        {
            AppendStatus($"无法打开 Windows 恢复设置：{exception.Message}");
        }
    }

    private void CancelClicked(object sender, RoutedEventArgs e)
    {
        _downloadCancellation?.Cancel();
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_downloadCancellation is null)
        {
            return;
        }

        e.Cancel = true;
        _closeAfterCancellation = true;
        AppendStatus("正在取消当前下载，然后关闭窗口。");
        _downloadCancellation.Cancel();
    }
}
