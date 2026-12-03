using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using PyroLauncher.Content;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop;

/// <summary>
/// Per-user Windows file type for .pyropack (the same keys the installer writes): Explorer shows the launcher's icon,
/// and opening a pack starts the import. Registered from the launcher too, so it covers copies the new installer never ran
/// for. A working association that points at another copy is left alone, unless this copy is the installed one.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class FileAssociation
{
    private const string ProgId = "PyroLauncher.pyropack";
    private const string Classes = @"Software\Classes\";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PyroLauncher";

    public static void EnsureRegistered()
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            var command = $"\"{exe}\" \"%1\"";
            using (var cmd = Registry.CurrentUser.OpenSubKey(Classes + ProgId + @"\shell\open\command"))
            using (var ext = Registry.CurrentUser.OpenSubKey(Classes + ModpackExporter.PyroExtension))
            {
                var current = cmd?.GetValue("") as string;
                var owned = ext?.GetValue("") as string == ProgId;
                if (owned && string.Equals(current, command, StringComparison.OrdinalIgnoreCase)) return;
                if (owned && TargetExists(current) && !IsInstalledCopy(exe)) return;
            }

            using (var prog = Registry.CurrentUser.CreateSubKey(Classes + ProgId))
            {
                prog.SetValue("", "PyroLauncher modpack");
                using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
                using var open = prog.CreateSubKey(@"shell\open\command");
                open.SetValue("", command);
            }
            using (var ext = Registry.CurrentUser.CreateSubKey(Classes + ModpackExporter.PyroExtension))
            {
                ext.SetValue("", ProgId);
                ext.SetValue("Content Type", "application/zip");
                using var withList = ext.CreateSubKey("OpenWithProgids");
                withList.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED: refresh Explorer icons
            Log.Info($"Registered {ModpackExporter.PyroExtension} for {exe}");
        }
        catch (Exception ex) { Log.Error("Could not register the .pyropack file type", ex); }
    }

    /// <summary>The exe in a <c>"path" "%1"</c> command still exists.</summary>
    private static bool TargetExists(string? command)
    {
        if (command is not { Length: > 1 } || command[0] != '"') return false;
        var end = command.IndexOf('"', 1);
        return end > 1 && File.Exists(command[1..end]);
    }

    private static bool IsInstalledCopy(string exe)
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") is string dir
            && string.Equals(Path.GetFullPath(Path.GetDirectoryName(exe)!).TrimEnd('\\'), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
