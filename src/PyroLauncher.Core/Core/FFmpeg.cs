using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PyroLauncher.UI;

namespace PyroLauncher.Core;

/// <summary>
/// The video decoder behind video backgrounds. It is not shipped with the launcher: an FFmpeg already on PATH is used,
/// otherwise a pinned static build (github.com/eugeneware/ffmpeg-static, GPL) is downloaded when the user asks for it.
/// </summary>
public static class FFmpeg
{
    private const string Release = "b6.1.1";
    private const string BaseUrl = "https://github.com/eugeneware/ffmpeg-static/releases/download/" + Release + "/";

    private static (string Asset, string Sha256)? Build
    {
        get
        {
            var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
            // There is no Windows ARM64 build; Windows on ARM runs the x64 one through emulation.
            if (OperatingSystem.IsWindows()) return ("ffmpeg-win32-x64.gz", "8883a3dffbd0a16cf4ef95206ea05283f78908dbfb118f73c83f4951dcc06d77");
            if (OperatingSystem.IsMacOS())
                return arm ? ("ffmpeg-darwin-arm64.gz", "8923876afa8db5585022d7860ec7e589af192f441c56793971276d450ed3bbfa")
                           : ("ffmpeg-darwin-x64.gz", "929b375c1182d956c51f7ac25e0b2b0411fb01f6f407aa15c9758efeb4242106");
            if (OperatingSystem.IsLinux())
                return arm ? ("ffmpeg-linux-arm64.gz", "754a678672298bc68156adff58aa7385a592c2b30b1d0ae8750c45c915c4bac0")
                           : ("ffmpeg-linux-x64.gz", "bfe8a8fc511530457b528c48d77b5737527b504a3797a9bc4866aeca69c2dffa");
            return null;
        }
    }

    private static string ExeName => OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
    private static string Folder => Path.Combine(AppPaths.Root, "tools", "ffmpeg-" + Release);
    private static string Installed => Path.Combine(Folder, ExeName);

    /// <summary>Full path of a usable FFmpeg, or null when it still has to be downloaded.</summary>
    public static string? Find()
    {
        if (File.Exists(Installed)) return Installed;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            // Relative entries would resolve against the current directory, so they are skipped.
            if (!Path.IsPathFullyQualified(dir)) continue;
            var candidate = Path.Combine(dir, ExeName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static Task? _installing;

    /// <summary>Downloads, verifies and unpacks FFmpeg. Calls made while one is running share it.</summary>
    public static Task InstallAsync() => _installing is { IsCompleted: false } t ? t : _installing = InstallCoreAsync();

    private static async Task InstallCoreAsync()
    {
        var build = Build ?? throw new PlatformNotSupportedException(L.T("Video backgrounds are not supported on this system."));
        var archive = Path.Combine(Folder, build.Asset);
        using var job = DownloadManager.Begin(L.T("Video player (FFmpeg)"));
        try
        {
            await Http.DownloadFileAsync(BaseUrl + build.Asset, archive, job.Token);
            await Task.Run(() =>
            {
                using (var fs = File.OpenRead(archive))
                    if (!Convert.ToHexString(SHA256.HashData(fs)).Equals(build.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new IOException(L.F("Checksum mismatch for {0}", build.Asset));
                var tmp = Installed + ".tmp";
                using (var src = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress))
                using (var dst = File.Create(tmp))
                    src.CopyTo(dst);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.Move(tmp, Installed, true);
            });
        }
        catch
        {
            job.Fail();
            throw;
        }
        finally
        {
            try { File.Delete(archive); } catch { /* left in the tools folder; replaced on the next try */ }
        }
    }
}
