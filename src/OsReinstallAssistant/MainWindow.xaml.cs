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
        AppendStatus("Ready. This application does not install an operating system or change disks or boot settings.");
    }

    private DistributionOption SelectedDistribution =>
        OperatingSystemBox.SelectedItem as DistributionOption
        ?? throw new InvalidOperationException("Select an operating system.");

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

        SourceButton.Content = windows ? "Open Microsoft recovery guidance" : "Open official download page";
        PrimaryButton.Content = windows ? "Review Windows recovery" : "Download and verify";

        if (windows)
        {
            BoundaryTitle.Text = "Windows recovery is destructive";
            BoundaryText.Text =
                "Microsoft Cloud rebuild is available only on supported Windows 11 systems and removes files, accounts, apps, and settings. " +
                "Back up first. After a separate confirmation, this app opens Windows Recovery settings; you must review Microsoft's recovery choices and confirm the actual rebuild there.";
        }
        else
        {
            BoundaryTitle.Text = "Linux installation is not automated";
            BoundaryText.Text =
                "The app downloads and verifies an official image, but a downloaded ISO cannot reinstall the running system by itself. " +
                "Images are several GiB and need free disk space. You need a separately booted installer or recovery environment. " +
                "This app will not write a USB, alter boot settings, repartition, erase, or reboot.";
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
            AppendStatus($"Could not open the official source: {exception.Message}");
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
                Title = "Save the official operating system image",
                FileName = source.ImageFileName,
                DefaultExt = ".iso",
                AddExtension = true,
                Filter = "ISO images (*.iso)|*.iso",
                InitialDirectory = initialDirectory,
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                AppendStatus("Image download cancelled before it started.");
                return;
            }

            if (!string.Equals(Path.GetExtension(dialog.FileName), ".iso", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Choose a destination ending in .iso.");
            }

            _downloadCancellation = new CancellationTokenSource();
            SetBusy(true);
            ProgressBar.Value = 0;
            ProgressText.Text = "Verifying the publisher's signed checksum manifest…";
            AppendStatus(
                $"Preparing {source.Distribution} {source.Version}, {source.Architecture}, {source.DesktopEnvironment}; language preference: {choice.Language}. " +
                "The installer will apply language and desktop preferences.");

            var progress = new Progress<DownloadProgress>(UpdateDownloadProgress);
            var service = new ImagePreparationService();
            PreparedImageResult result = await service.PrepareAsync(
                source,
                dialog.FileName,
                progress,
                _downloadCancellation.Token);

            ProgressBar.Value = 100;
            ProgressText.Text = "Publisher signature and image digest verified.";
            AppendStatus(
                $"Verified and saved to {result.Path}. {result.Algorithm}: {result.Digest}. This prepares media only; it does not install an operating system.");
            MessageBox.Show(
                $"The publisher signature and {result.Algorithm} image digest were verified.\n\n" +
                $"Saved to: {result.Path}\n\n" +
                $"Language preference: {choice.Language}\n\n" +
                "This image is prepared only. A separately booted installer or recovery environment is still required.",
                "Image verified",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException) when (_downloadCancellation?.IsCancellationRequested == true)
        {
            ProgressText.Text = "Download cancelled. Incomplete data was discarded.";
            AppendStatus("Download cancelled. The incomplete image was discarded.");
        }
        catch (Exception exception)
        {
            ProgressText.Text = "Preparation failed. No image was marked verified.";
            AppendStatus($"Preparation failed; no verified image was produced: {exception.Message}");
            MessageBox.Show(
                $"The image was not marked verified.\n\n{exception.Message}",
                "Download or verification failed",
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
            ?? throw new InvalidOperationException("Select a release version.");
        string architecture = ArchitectureBox.SelectedItem as string
            ?? throw new InvalidOperationException("Select an architecture.");
        string desktop = DesktopBox.SelectedItem as string
            ?? throw new InvalidOperationException("Select a desktop environment.");
        string language = (LanguageBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
            ?? throw new InvalidOperationException("Select a language preference.");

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
            ProgressText.Text = $"{progress.BytesReceived / (1024d * 1024 * 1024):0.00} GiB downloaded";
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
            "Windows Cloud rebuild removes personal files, accounts, applications, and settings. Back up important data first and keep the PC connected to power and the internet. " +
            "This app will only open Settings > System > Recovery. You must review Microsoft's recovery choices and confirm the actual rebuild separately in Windows. Continue?",
            "Confirm Windows Recovery handoff",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            AppendStatus("Windows Recovery handoff cancelled. No system changes were made.");
            return;
        }

        try
        {
            WindowsRecoveryLauncher.OpenRecoverySettings(userConfirmed: true);
            AppendStatus("Opened Windows Recovery settings. The Windows operation has not been started.");
        }
        catch (Exception exception)
        {
            AppendStatus($"Could not open Windows Recovery settings: {exception.Message}");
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
        AppendStatus("Cancelling the active download before closing.");
        _downloadCancellation.Cancel();
    }
}
