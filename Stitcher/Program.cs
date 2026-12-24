namespace Stitcher;

/// <summary>
/// Application entry point handling both Windows Explorer CLI invocations (client mode)
/// and the persistent system tray background service (server mode).
/// </summary>
internal static class Program
{
    private const string SingleInstanceMutexName = "Global\\Stitcher_SingleInstance_Mutex_v1";

    [STAThread]
    private static void Main(string[] args)
    {
        // Configure global exception handlers to prevent silent crashes
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowFatalError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) ShowFatalError(ex);
        };

        ApplicationConfiguration.Initialize();

        // Client mode: invoked from Windows Explorer context menu with command arguments
        if (args.Length >= 1 && TryParseClientArgs(args, out PackCommandType command, out string targetPath))
        {
            bool sent = IpcClient.SendToTrayServer(command, targetPath);
            if (!sent)
            {
                MessageBox.Show(
                    "Unable to connect to the Stitcher background service.",
                    "Stitcher — Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
            return;
        }

        // Server mode: ensure only a single tray instance is running system-wide
        bool launchedInBackground = args.Length > 0 &&
            string.Equals(args[0], "--background", StringComparison.OrdinalIgnoreCase);

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            if (!launchedInBackground)
            {
                MessageBox.Show(
                    "Stitcher is already running in the system tray.",
                    "Stitcher",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
            }
            return;
        }

        Application.Run(new TrayApplicationContext(launchedInBackground));
    }

    /// <summary>
    /// Parses CLI flags passed by Windows Explorer shell commands into an IPC command and target path.
    /// </summary>
    private static bool TryParseClientArgs(string[] args, out PackCommandType command, out string targetPath)
    {
        command = PackCommandType.ImmediateClipboard;
        targetPath = args.Length >= 2 ? args[1] : string.Empty;

        return args[0].ToLowerInvariant() switch
        {
            "--clipboard" => Assign(out command, PackCommandType.ImmediateClipboard, requiresPath: true, targetPath),
            "--file" => Assign(out command, PackCommandType.ImmediateFile, requiresPath: true, targetPath),
            "--bundle-add" => Assign(out command, PackCommandType.BundleAdd, requiresPath: true, targetPath),
            "--bundle-copy" => Assign(out command, PackCommandType.BundleCopy, requiresPath: false, targetPath),
            "--bundle-save" => Assign(out command, PackCommandType.BundleSave, requiresPath: false, targetPath),
            "--bundle-clear" => Assign(out command, PackCommandType.BundleClear, requiresPath: false, targetPath),
            _ => false
        };
    }

    private static bool Assign(out PackCommandType target, PackCommandType value, bool requiresPath, string path)
    {
        target = value;
        return !requiresPath || !string.IsNullOrWhiteSpace(path);
    }

    private static void ShowFatalError(Exception ex)
    {
        MessageBox.Show(
            $"Unexpected error:\n{ex.Message}",
            "Stitcher — Error",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error
        );
    }
}
