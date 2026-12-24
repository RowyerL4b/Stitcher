using System.Diagnostics;
using Microsoft.Win32;

namespace Stitcher;

/// <summary>
/// Manages Windows Explorer cascading context menu entries under HKEY_CURRENT_USER.
/// </summary>
public static class ShellMenuRegistrar
{
    private const string MenuKeyName = "Stitcher";

    // Registry paths for right-clicking files and folders
    private static readonly string[] SelectionRoots = new[]
    {
        @"Software\Classes\*\shell\" + MenuKeyName,
        @"Software\Classes\Directory\shell\" + MenuKeyName
    };

    // Registry paths for right-clicking empty folder or desktop backgrounds
    private static readonly string[] BackgroundRoots = new[]
    {
        @"Software\Classes\Directory\Background\shell\" + MenuKeyName,
        @"Software\Classes\DesktopBackground\shell\" + MenuKeyName
    };

    /// <summary>
    /// Checks whether the Stitcher context menu is currently registered in the user registry.
    /// </summary>
    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SelectionRoots[0]);
        return key is not null;
    }

    /// <summary>
    /// Registers or refreshes all cascading shell menu commands and visual properties.
    /// </summary>
    public static void Register(AppSettings settings)
    {
        string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Unable to resolve executable path.");

        // 1. Register full context menu for selected files and folders
        foreach (var rootPath in SelectionRoots)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(rootPath, throwOnMissingSubKey: false); } catch { }

            using var rootKey = Registry.CurrentUser.CreateSubKey(rootPath);
            ApplyRootVisuals(rootKey, exePath, settings);

            using var shellKey = rootKey.CreateSubKey("shell");

            CreateCommandItem(shellKey, "01_Copy", "Copy to Clipboard", $"\"{exePath}\" --clipboard \"%1\"");
            CreateCommandItem(shellKey, "02_Save", "Save as File...", $"\"{exePath}\" --file \"%1\"");

            // Nested "Bundle" submenu
            using var bundleKey = shellKey.CreateSubKey("03_Bundle");
            bundleKey.SetValue("MUIVerb", "Bundle");
            bundleKey.SetValue("SubCommands", string.Empty);
            bundleKey.SetValue("CommandFlags", 0x20); // ECF_SEPARATORBEFORE

            using var bundleShell = bundleKey.CreateSubKey("shell");
            CreateCommandItem(bundleShell, "01_Add", "Add to Bundle", $"\"{exePath}\" --bundle-add \"%1\"");
            CreateCommandItem(bundleShell, "02_CopyBundle", "Copy Bundle to Clipboard", $"\"{exePath}\" --bundle-copy", separatorBefore: true);
            CreateCommandItem(bundleShell, "03_SaveBundle", "Save Bundle as File...", $"\"{exePath}\" --bundle-save");
            CreateCommandItem(bundleShell, "04_ClearBundle", "Clear Bundle", $"\"{exePath}\" --bundle-clear", separatorBefore: true);
        }

        // 2. Register bundle-management actions for empty folder and desktop backgrounds
        foreach (var bgRootPath in BackgroundRoots)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(bgRootPath, throwOnMissingSubKey: false); } catch { }

            using var rootKey = Registry.CurrentUser.CreateSubKey(bgRootPath);
            ApplyRootVisuals(rootKey, exePath, settings);

            using var shellKey = rootKey.CreateSubKey("shell");
            CreateCommandItem(shellKey, "01_CopyBundle", "Copy Bundle to Clipboard", $"\"{exePath}\" --bundle-copy");
            CreateCommandItem(shellKey, "02_SaveBundle", "Save Bundle as File...", $"\"{exePath}\" --bundle-save");
            CreateCommandItem(shellKey, "03_ClearBundle", "Clear Bundle", $"\"{exePath}\" --bundle-clear", separatorBefore: true);
        }
    }

    private static void ApplyRootVisuals(RegistryKey rootKey, string exePath, AppSettings settings)
    {
        rootKey.SetValue("MUIVerb", "Stitcher");
        rootKey.SetValue("SubCommands", string.Empty);

        if (settings.ShowContextMenuIcon)
            rootKey.SetValue("Icon", $"\"{exePath}\",0");

        if (string.Equals(settings.ContextMenuPosition, "Top", StringComparison.OrdinalIgnoreCase))
            rootKey.SetValue("Position", "Top");
        else if (string.Equals(settings.ContextMenuPosition, "Bottom", StringComparison.OrdinalIgnoreCase))
            rootKey.SetValue("Position", "Bottom");
    }

    private static void CreateCommandItem(RegistryKey parentShell, string keyName, string label, string commandLine, bool separatorBefore = false)
    {
        using var itemKey = parentShell.CreateSubKey(keyName);
        itemKey.SetValue("MUIVerb", label);
        if (separatorBefore)
            itemKey.SetValue("CommandFlags", 0x20); // ECF_SEPARATORBEFORE

        using var cmdKey = itemKey.CreateSubKey("command");
        cmdKey.SetValue(string.Empty, commandLine);
    }

    /// <summary>
    /// Removes all Stitcher context menu entries from the current user's registry.
    /// </summary>
    public static void Unregister()
    {
        foreach (var rootPath in SelectionRoots)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(rootPath, throwOnMissingSubKey: false); } catch { }
        }

        foreach (var bgRootPath in BackgroundRoots)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(bgRootPath, throwOnMissingSubKey: false); } catch { }
        }
    }
}
