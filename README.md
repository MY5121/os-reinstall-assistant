# 系统重装助手

用于查找、下载和验证官方 Windows 与 Linux 重装方案的 Windows 桌面助手。本工具用于准备镜像，**不是操作系统安装程序**。

## 支持范围

- **Windows 11：** 显示 Microsoft 云端重置警告，并且只有在用户明确确认后才打开 Windows“恢复”设置。云端重置仅适用于受支持且满足要求的 Windows 11 系统；Microsoft 会删除文件、账户、应用和设置。用户仍须在 Windows 中审阅并确认实际操作。本应用不会启动重装，也不会下载 Windows ISO。
- **Ubuntu Desktop、Linux Mint、Fedora Workstation、Debian Live 和 openSUSE：** 通过发行商提供的 HTTPS 路径下载指定版本。先使用固定的 OpenPGP 指纹验证发行商签名校验清单，再验证 ISO 摘要，只有全部通过才标记为已准备。当前发行版本目录是明确固定的快照；发行商发布新版本或轮换密钥时必须更新目录。未知版本或密钥变更会直接失败，不会绕过验证。
- 版本、架构、桌面环境选项仅限于所选镜像实际支持的内容。语言和部分桌面偏好可在后续安装程序中选择，不会改写已下载的 ISO。

## 安全边界

Windows 流程只有在应用内单独确认后才打开 **“设置 > 系统 > 恢复”**。请先备份数据。本应用不会分区或擦除磁盘、修改启动配置、禁用 Secure Boot 或 BitLocker、提升权限或自动重启。

Linux 支持在保存并验证镜像后结束。准备好的 ISO 本身不能重装当前运行的系统。用户仍需另行启动可独立运行的安装程序或恢复环境；受支持的 Linux发行版没有统一的官方、安全、无 USB 的通用安装路径。本应用不会写入可启动介质，也不会修改启动设置。

Microsoft Windows 下载页面没有稳定的公开 ISO 下载 API，也没有面向通用场景的公开 ISO 校验摘要。因此，本应用不会声称能够下载或验证 Windows ISO。若系统支持，请使用 Microsoft 内置恢复流程；其他支持场景请使用 Microsoft 官方下载页面。

## 在本机运行

安装 .NET 10 SDK，然后从仓库根目录运行：

```powershell
dotnet run --project .\src\OsReinstallAssistant\OsReinstallAssistant.csproj
```

本应用不要求管理员权限。只有用户接受警告后才会打开 Windows“恢复”设置。

## 发布独立 Windows 应用

在仓库根目录运行：

```powershell
dotnet publish .\src\OsReinstallAssistant\OsReinstallAssistant.csproj `
  --configuration Release `
  --runtime win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  --output .\dist\win-x64
```

运行 `.\dist\win-x64\OsReinstallAssistant.exe`。发布产物包含其 .NET 运行时；仓库源代码是公开交付物。生成的 `dist`目录是本地构建产物，不会提交到仓库。

可执行文件尚未进行 Authenticode 签名。运行时不要关闭 SmartScreen、Microsoft Defender 或其他安全保护，应从审阅后的源代码构建。

## 验证应用

```powershell
dotnet run --project .\tests\OsReinstallAssistant.Tests\OsReinstallAssistant.Tests.csproj
```

测试使用小型内存测试夹具，不会下载操作系统镜像，不会调用 Windows“恢复”，也不会修改磁盘或启动设置。

如需检查当前发行商校验和、签名及密钥端点，但不下载任何 ISO，请运行：

```powershell
dotnet run --project .\tests\OsReinstallAssistant.Tests\OsReinstallAssistant.Tests.csproj -- --live-metadata
```

## 信任与源维护

发行商端点和受信任密钥指纹配置在 `src/OsReinstallAssistant/Services/OfficialImageCatalog.cs` 中。发行版本列表和资源文件名是截至 2026 年 12 月依据官方来源核对的快照。指纹来自各发行版公开的验证指南。密钥下载本身不被直接信任：下载的公钥必须与固定指纹匹配，校验清单签名必须通过，镜像摘要必须与签名清单一致。HTTPS 重定向仅允许 HTTPS；对于 Linux Mint、Fedora 和 openSUSE，本应用只允许发行商规范下载路径访问所选镜像站，然后验证发行商签名和摘要。

对于 openSUSE Tumbleweed，镜像 URL 使用发行商的 `Current.iso` 别名，而签名校验清单使用带日期的快照文件名。本应用会检查精确的签名文件名；如果从元数据验证到下载期间别名发生变化，将拒绝该镜像。

只有在核对相应发行版的官方版本和验证文档后，才能更新发布文件名、校验清单或签名路由和密钥指纹。不要移除验证关卡，也不要静默回退到未签名摘要。

## 官方参考

- [Microsoft 云端重置](https://support.microsoft.com/en-gb/windows/experience/backup-recovery/cloud-rebuild)
- [Microsoft Windows 下载](https://www.microsoft.com/software-download/windows11)
- [Ubuntu 镜像验证](https://documentation.ubuntu.com/security/software-integrity/image-verification/)
- [Linux Mint 下载与验证](https://www.linuxmint.com/download.php) · [验证指南](https://linuxmint-installation-guide.readthedocs.io/en/latest/verify.html)
- [Fedora Workstation 下载与验证](https://fedoraproject.org/workstation/download)
- [Debian 镜像验证](https://www.debian.org/CD/verify)
- [openSUSE Leap](https://get.opensuse.org/leap/) · [Tumbleweed](https://get.opensuse.org/tumbleweed/)
- [.NET 支持策略](https://dotnet.microsoft.com/en-us/platform/support/policy)
