# OS Reinstall Assistant

A Windows desktop assistant for finding, downloading, and verifying official Windows and Linux reinstall routes. This is a preparation tool, **not an operating-system installer**.

## What it supports

- **Windows 11:** Shows Microsoft's Cloud rebuild warning and, only after an explicit confirmation, opens Windows Recovery settings. Cloud rebuild requires a supported Windows 11 release with the October 2026 update or later. Microsoft removes files, accounts, apps, and settings; the user must review and confirm the operation in Windows. The app does not start the rebuild or download a Windows ISO.
- **Ubuntu Desktop, Linux Mint, Fedora Workstation, Debian Live, and openSUSE:** Downloads a catalogued release through publisher-provided HTTPS routes. It verifies the publisher's signed checksum manifest with a pinned OpenPGP fingerprint, then verifies the ISO digest before marking it ready. The current release catalog is intentionally explicit and must be updated when publishers release new versions or rotate signing keys. Unknown releases or changed signing keys fail closed.
- The version, architecture, and image/desktop options are limited to what each selected image supports. Language and some desktop preferences are choices made later in that distribution's installer; they do not customize the downloaded ISO.

## Safe boundary

The Windows route only opens **Settings > System > Recovery** after a separate app confirmation. Back up files first. The app never partitions or erases a disk, alters boot configuration, disables Secure Boot or BitLocker, escalates privileges, or reboots.

Linux support ends after a verified image is saved. A prepared ISO cannot reinstall the currently running OS by itself. A separately booted installer or recovery environment is required; there is no single official, safe, generic USB-free install path across the supported Linux distributions. The app does not write bootable media or change boot settings.

The Microsoft Windows download page does not provide a stable public ISO-download API or a general published ISO checksum. Therefore this app does not claim to download or verify a Windows ISO. Use Microsoft's built-in recovery route where available, or its official download page for other supported workflows.

## Run locally

Install the .NET 10 SDK, then from the repository root run:

```powershell
dotnet run --project .\src\OsReinstallAssistant\OsReinstallAssistant.csproj
```

The app does not require administrator privileges. Windows Recovery is opened only after the user accepts the warning.

## Publish a self-contained Windows app

From the repository root:

```powershell
dotnet publish .\src\OsReinstallAssistant\OsReinstallAssistant.csproj `
  --configuration Release `
  --runtime win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  --output .\dist\win-x64
```

Run `.\dist\win-x64\OsReinstallAssistant.exe`. The published app includes its .NET runtime; the repository source is the public deliverable. The generated `dist` directory is local build output and is not committed.

The executable is not Authenticode-signed. Do not disable SmartScreen, Defender, or other security controls to run it; build from the reviewed source instead.

## Verify the app

```powershell
dotnet run --project .\tests\OsReinstallAssistant.Tests\OsReinstallAssistant.Tests.csproj
```

Tests use small in-memory fixtures. They do not download OS images, invoke Windows Recovery, or modify disks or boot settings.

To audit current publisher checksum/signature/key endpoints without downloading any ISO, run:

```powershell
dotnet run --project .\tests\OsReinstallAssistant.Tests\OsReinstallAssistant.Tests.csproj -- --live-metadata
```

## Trust and source maintenance

Publisher endpoints and trusted key fingerprints are configured in `src/OsReinstallAssistant/Services/OfficialImageCatalog.cs`. The release list and asset filenames are a snapshot checked against official sources in December 2026. The fingerprints are based on each distribution's published verification guidance. Key retrieval is not itself trusted: downloaded public keys must match a pinned fingerprint, the manifest signature must verify, and the image digest must match the signed manifest. HTTPS redirects are limited to HTTPS; for Linux Mint, Fedora, and openSUSE, the app follows only the publisher's canonical download route to its selected mirror, then verifies the publisher signature and digest.

For openSUSE Tumbleweed, the image URL uses the publisher's `Current.iso` alias while the signed checksum names its dated snapshot. The app checks that exact signed filename and rejects the image if the alias changes between metadata verification and download.

Update release filenames, manifest/signature routes, and signing-key fingerprints only after checking the relevant distribution's official release and verification documentation. Do not remove the verification gate or silently fall back to an unsigned digest.

## Official references

- [Microsoft Cloud rebuild](https://support.microsoft.com/en-gb/windows/experience/backup-recovery/cloud-rebuild)
- [Microsoft Windows downloads](https://www.microsoft.com/software-download/windows11)
- [Ubuntu image verification](https://documentation.ubuntu.com/security/software-integrity/image-verification/)
- [Linux Mint download and verification](https://www.linuxmint.com/download.php) · [verification guide](https://linuxmint-installation-guide.readthedocs.io/en/latest/verify.html)
- [Fedora Workstation download and verification](https://fedoraproject.org/workstation/download)
- [Debian image verification](https://www.debian.org/CD/verify)
- [openSUSE Leap](https://get.opensuse.org/leap/) · [Tumbleweed](https://get.opensuse.org/tumbleweed/)
- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
