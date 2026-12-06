using System.IO;
using System.Security;
using FlashTool.App.Localization;
using FlashTool.Core.Shell;
using FlashTool.Platform.Windows;
using Microsoft.Win32;

namespace FlashTool.App.Services;

/// <summary>
/// "Open with FlashTool" in the Windows Explorer context menu. FlashTool always runs elevated (raw disk access needs it),
/// so the item is written for every user of the computer under HKLM\Software\Classes; the default programs of the files
/// are not changed. For each extension:
/// <list type="bullet">
/// <item>SystemFileAssociations\.ext\shell\FlashTool.Open: the menu item itself (on Windows 11 under "Show more options");</item>
/// <item>.ext\OpenWithList\FlashTool.exe and Applications\FlashTool.exe\SupportedTypes: FlashTool in the
/// "Open with" submenu, which Windows 11 shows in its short menu too.</item>
/// </list>
/// What was written is recorded in HKLM\Software\FlashTool\ExplorerMenu, so that it can be removed exactly,
/// also by the MSI installer when the program is uninstalled (<c>FlashTool.exe --unregister-explorer-menu</c>).
/// </summary>
public sealed class ExplorerMenu
{
    public const string RegisterSwitch = "--register-explorer-menu";
    public const string UnregisterSwitch = "--unregister-explorer-menu";

    private const string Classes = @"Software\Classes";
    private const string Verb = "FlashTool.Open";
    private const string StateKey = @"Software\FlashTool\ExplorerMenu";
    private const string ProductKey = @"Software\FlashTool";

    private readonly string _exe;
    private readonly string _exeName;

    private ExplorerMenu(string exe)
    {
        _exe = exe;
        _exeName = Path.GetFileName(exe);
    }

    private static RegistryKey Root => Registry.LocalMachine;

    private string Command => $"\"{_exe}\" \"%1\"";

    /// <summary>The menu for this process; null when it is not started from its own exe (for example "dotnet FlashTool.dll").</summary>
    public static ExplorerMenu? ForThisProcess()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new ExplorerMenu(exe);
    }

    /// <summary>Extensions the item is registered for now (".img", ".xz"...); empty when it is off.</summary>
    public IReadOnlyList<string> Registered()
    {
        using var state = Root.OpenSubKey(StateKey);
        return state?.GetValue("Extensions") is string[] list ? list : [];
    }

    /// <summary>The program the item starts; null when it is off.</summary>
    public string? RegisteredExecutable()
    {
        using var state = Root.OpenSubKey(StateKey);
        return state?.GetValue("Executable") as string;
    }

    /// <summary>Adds the item (and FlashTool to the "Open with" list) for exactly these extensions.</summary>
    public void Register(IReadOnlyList<string> extensions)
    {
        if (extensions.Count == 0)
        {
            throw new ArgumentException("No extensions.", nameof(extensions));
        }

        var title = Loc.Get("ExplorerMenu_Verb");

        // Extensions dropped from the list since the last time lose the item; the rest are written anew.
        bool createdApplication;
        using (var state = Root.OpenSubKey(StateKey))
        {
            var old = state?.GetValue("Extensions") as string[] ?? [];
            foreach (var ext in old.Except(extensions, StringComparer.OrdinalIgnoreCase))
            {
                RemoveExtension(ext);
            }

            if (state is not null)
            {
                createdApplication = state.GetValue("CreatedApplicationKey") is int created && created != 0;
            }
            else
            {
                using var existing = Root.OpenSubKey($@"{Classes}\Applications\{_exeName}");
                createdApplication = existing is null;
            }
        }

        using (var app = Root.CreateSubKey($@"{Classes}\Applications\{_exeName}"))
        {
            app.SetValue("FriendlyAppName", "FlashTool");
            using (var command = app.CreateSubKey(@"shell\open\command"))
            {
                command.SetValue(string.Empty, Command);
            }

            using (var icon = app.CreateSubKey("DefaultIcon"))
            {
                icon.SetValue(string.Empty, $"\"{_exe}\",0");
            }

            app.DeleteSubKeyTree("SupportedTypes", throwOnMissingSubKey: false);
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (var ext in extensions)
            {
                types.SetValue(ext, string.Empty);
            }
        }

        foreach (var ext in extensions)
        {
            using (var verb = Root.CreateSubKey($@"{Classes}\SystemFileAssociations\{ext}\shell\{Verb}"))
            {
                verb.SetValue("MUIVerb", title);
                verb.SetValue("Icon", $"\"{_exe}\",0");

                // FlashTool opens one image at a time: offer the item for a single file only.
                verb.SetValue("MultiSelectModel", "Single");
                using var command = verb.CreateSubKey("command");
                command.SetValue(string.Empty, Command);
            }

            Root.CreateSubKey($@"{Classes}\{ext}\OpenWithList\{_exeName}").Dispose();
        }

        using (var state = Root.CreateSubKey(StateKey))
        {
            state.SetValue("Extensions", extensions.ToArray(), RegistryValueKind.MultiString);
            state.SetValue("Executable", _exe);
            state.SetValue("CreatedApplicationKey", createdApplication ? 1 : 0, RegistryValueKind.DWord);
        }

        NotifyShell();
    }

    /// <summary>Removes everything <see cref="Register"/> wrote.</summary>
    public void Unregister()
    {
        string[] old;
        bool createdApplication;
        using (var state = Root.OpenSubKey(StateKey))
        {
            if (state is null)
            {
                return;
            }

            old = state.GetValue("Extensions") as string[] ?? [];
            createdApplication = state.GetValue("CreatedApplicationKey") is int created && created != 0;
        }

        foreach (var ext in old)
        {
            RemoveExtension(ext);
        }

        var appPath = $@"{Classes}\Applications\{_exeName}";
        if (createdApplication)
        {
            Root.DeleteSubKeyTree(appPath, throwOnMissingSubKey: false);
        }
        else
        {
            // The key was there before FlashTool added itself: keep it, and take back only what was added.
            using var app = Root.OpenSubKey(appPath, writable: true);
            if (app is not null)
            {
                app.DeleteSubKeyTree("SupportedTypes", throwOnMissingSubKey: false);
                app.DeleteValue("FriendlyAppName", throwOnMissingValue: false);
            }
        }

        Root.DeleteSubKeyTree(StateKey, throwOnMissingSubKey: false);
        DeleteIfEmpty(ProductKey);
        NotifyShell();
    }

    /// <summary>
    /// Brings the item in line with this copy of the program at startup:
    /// <list type="bullet">
    /// <item>after the program has been moved (or a newer copy put elsewhere) the item would start a file that is gone:
    /// it is pointed at this copy; an item that starts another existing copy is left alone;</item>
    /// <item>the installer writes the title in the language of Windows: it is written again in the language of the program.</item>
    /// </list>
    /// </summary>
    public void Repair()
    {
        var exe = RegisteredExecutable();
        var extensions = Registered();
        if (exe is null || extensions.Count == 0)
        {
            return;
        }

        var ours = string.Equals(exe, _exe, StringComparison.OrdinalIgnoreCase);
        if ((!ours && !File.Exists(exe)) || (ours && RegisteredTitle(extensions[0]) != Loc.Get("ExplorerMenu_Verb")))
        {
            Register(extensions);
        }
    }

    /// <summary>
    /// Handles the switches the MSI installer starts the program with; true when one was given (the program then exits
    /// without a window). The installer runs as LocalSystem, so the extensions are not taken from user settings:
    /// an item that is there keeps its list (an upgrade must not undo the user's choice), otherwise the defaults are used.
    /// </summary>
    public static bool TryRunSwitch(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length != 1 || (args[0] != RegisterSwitch && args[0] != UnregisterSwitch))
        {
            return false;
        }

        try
        {
            if (ForThisProcess() is not { } menu)
            {
                exitCode = 2;
                return true;
            }

            if (args[0] == UnregisterSwitch)
            {
                // Removing one copy (say the .NET 8 one) leaves an item that starts another existing copy.
                var target = menu.RegisteredExecutable();
                if (target is null || string.Equals(target, menu._exe, StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
                {
                    menu.Unregister();
                }
            }
            else
            {
                var registered = menu.Registered();
                menu.Register(registered.Count > 0 ? registered : ExplorerMenuExtensions.Defaults);
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            exitCode = 1;
        }

        return true;
    }

    /// <summary>The exceptions a registry change can fail with.</summary>
    public static bool IsRegistryError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;

    private static string? RegisteredTitle(string ext)
    {
        using var verb = Root.OpenSubKey($@"{Classes}\SystemFileAssociations\{ext}\shell\{Verb}");
        return verb?.GetValue("MUIVerb") as string;
    }

    private void RemoveExtension(string ext)
    {
        Root.DeleteSubKeyTree($@"{Classes}\SystemFileAssociations\{ext}\shell\{Verb}", throwOnMissingSubKey: false);
        DeleteIfEmpty($@"{Classes}\SystemFileAssociations\{ext}\shell");
        DeleteIfEmpty($@"{Classes}\SystemFileAssociations\{ext}");
        Root.DeleteSubKeyTree($@"{Classes}\{ext}\OpenWithList\{_exeName}", throwOnMissingSubKey: false);
        DeleteIfEmpty($@"{Classes}\{ext}\OpenWithList");
        DeleteIfEmpty($@"{Classes}\{ext}");
    }

    /// <summary>Deletes a key that has neither values nor subkeys (one FlashTool created and emptied).</summary>
    private static void DeleteIfEmpty(string path)
    {
        using (var key = Root.OpenSubKey(path))
        {
            if (key is null || key.SubKeyCount > 0 || key.ValueCount > 0)
            {
                return;
            }
        }

        try
        {
            Root.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
        catch (InvalidOperationException)
        {
            // Got a subkey in the meantime.
        }
    }

    /// <summary>Tells Explorer that associations changed, so that open windows show the new menu at once.</summary>
    private static void NotifyShell() => ShellNotifications.AssociationsChanged();
}
