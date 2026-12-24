using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Stitcher;

/// <summary>
/// Manages the background system tray icon, context menu state, IPC listener, and packing workflows.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private readonly AppSettings _settings;
    private readonly BundleStorage _bundle;
    private readonly IpcServer _ipcServer;
    private readonly NotifyIcon _notifyIcon;

    private readonly System.Drawing.Icon _idleIcon;
    private readonly System.Drawing.Icon _successIcon;
    private readonly System.Drawing.Icon[] _busyFrames;
    private readonly System.Windows.Forms.Timer _animationTimer;
    private readonly System.Windows.Forms.Timer _statusResetTimer;

    private readonly ToolStripMenuItem _bundleStatusMenuItem;
    private readonly ToolStripMenuItem _copyBundleMenuItem;
    private readonly ToolStripMenuItem _saveBundleMenuItem;
    private readonly ToolStripMenuItem _clearBundleMenuItem;
    private readonly ToolStripSeparator _bundleActionsSeparator;

    private readonly ToolStripMenuItem _notificationsMenuItem;
    private readonly ToolStripMenuItem _removeOnExitMenuItem;

    private readonly Control _uiInvoker;
    private string? _lastSavedFilePath;
    private int _currentFrameIndex;

    public TrayApplicationContext(bool launchedInBackground)
    {
        _settings = AppSettings.Load();
        _bundle = new BundleStorage();

        // Hidden control used to marshal background IPC events onto the WinForms UI thread
        _uiInvoker = new Control();
        _uiInvoker.CreateControl();

        _idleIcon = TrayIconPainter.CreateIdleIcon();
        _successIcon = TrayIconPainter.CreateSuccessIcon();
        _busyFrames = TrayIconPainter.CreateBusyFrames();

        // Dynamic bundle section (action items remain hidden until files are staged)
        _bundleStatusMenuItem = new ToolStripMenuItem("Bundle: Empty") { Enabled = false };

        _copyBundleMenuItem = new ToolStripMenuItem("Copy Bundle to Clipboard") { Visible = false };
        _copyBundleMenuItem.Click += (_, _) => ExecuteBundlePack(toFile: false);

        _saveBundleMenuItem = new ToolStripMenuItem("Save Bundle as File...") { Visible = false };
        _saveBundleMenuItem.Click += (_, _) => ExecuteBundlePack(toFile: true);

        _clearBundleMenuItem = new ToolStripMenuItem("Clear Bundle") { Visible = false };
        _clearBundleMenuItem.Click += (_, _) => ClearBundleWithFeedback();

        _bundleActionsSeparator = new ToolStripSeparator { Visible = false };

        // Settings submenu
        _notificationsMenuItem = new ToolStripMenuItem("Notifications")
        {
            Checked = _settings.ShowNotifications,
            CheckOnClick = true
        };
        _notificationsMenuItem.Click += (_, _) =>
        {
            _settings.ShowNotifications = _notificationsMenuItem.Checked;
            _settings.Save();
        };

        var minimalToastMenuItem = new ToolStripMenuItem("Minimal Notification Bar")
        {
            Checked = _settings.MinimalNotification,
            CheckOnClick = true
        };
        minimalToastMenuItem.Click += (_, _) =>
        {
            _settings.MinimalNotification = minimalToastMenuItem.Checked;
            _settings.Save();
        };

        if (!ShellMenuRegistrar.IsRegistered())
            ShellMenuRegistrar.Register(_settings);

        _removeOnExitMenuItem = new ToolStripMenuItem("Remove Menu on Exit")
        {
            Checked = _settings.RemoveMenuOnExit,
            CheckOnClick = true
        };
        _removeOnExitMenuItem.Click += (_, _) =>
        {
            _settings.RemoveMenuOnExit = _removeOnExitMenuItem.Checked;
            _settings.Save();
        };

        var openSettingsItem = new ToolStripMenuItem("Edit appsettings.json...");
        openSettingsItem.Click += (_, _) => OpenSettingsFile();

        var contextIconMenuItem = new ToolStripMenuItem("Show Context Menu Icon")
        {
            Checked = _settings.ShowContextMenuIcon,
            CheckOnClick = true
        };
        contextIconMenuItem.Click += (_, _) =>
        {
            _settings.ShowContextMenuIcon = contextIconMenuItem.Checked;
            _settings.Save();
            ShellMenuRegistrar.Register(_settings);
        };

        var settingsSubMenu = new ToolStripMenuItem("Settings");
        settingsSubMenu.DropDownItems.Add(_notificationsMenuItem);
        settingsSubMenu.DropDownItems.Add(minimalToastMenuItem);
        settingsSubMenu.DropDownItems.Add(_removeOnExitMenuItem);
        settingsSubMenu.DropDownItems.Add(contextIconMenuItem);
        settingsSubMenu.DropDownItems.Add(new ToolStripSeparator());
        settingsSubMenu.DropDownItems.Add(openSettingsItem);

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitApplication();

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.Add(_bundleStatusMenuItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_copyBundleMenuItem);
        contextMenu.Items.Add(_saveBundleMenuItem);
        contextMenu.Items.Add(_clearBundleMenuItem);
        contextMenu.Items.Add(_bundleActionsSeparator);
        contextMenu.Items.Add(settingsSubMenu);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = "Stitcher — Bundle: Empty",
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _notifyIcon.BalloonTipClicked += (_, _) => RevealFileInExplorer(_lastSavedFilePath);

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                // Open the tray context menu on left-click in addition to right-click
                var showMenuMethod = typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                showMenuMethod?.Invoke(_notifyIcon, null);
            }
        };

        _animationTimer = new System.Windows.Forms.Timer { Interval = 140 };
        _animationTimer.Tick += (_, _) => AdvanceBusyAnimation();

        _statusResetTimer = new System.Windows.Forms.Timer { Interval = 2500 };
        _statusResetTimer.Tick += (_, _) => ResetToIdleState();

        _bundle.Changed += () => RunOnUiThread(UpdateBundleMenuState);

        _ipcServer = new IpcServer();
        _ipcServer.ActivityStarted += () => RunOnUiThread(StartBusyAnimation);
        _ipcServer.BatchReady += request => RunOnUiThread(() => ProcessIncomingCommandAsync(request));
        _ipcServer.Start();

        if (!launchedInBackground)
        {
            NotifyUser("Stitcher Active", "Right-click files or folders in Explorer to pack context.", ToolTipIcon.Info);
        }
    }

    private void UpdateBundleMenuState()
    {
        var summary = _bundle.GetSummary();
        bool hasItems = summary.FileCount > 0;

        _copyBundleMenuItem.Visible = hasItems;
        _saveBundleMenuItem.Visible = hasItems;
        _clearBundleMenuItem.Visible = hasItems;
        _bundleActionsSeparator.Visible = hasItems;

        if (hasItems)
        {
            string info = $"{summary.FileCount} files | {ContextBuilder.FormatSize(summary.TotalBytes)} | ~{summary.EstimatedTokens:N0} tokens";
            _bundleStatusMenuItem.Text = $"Bundle: {info}";
            _notifyIcon.Text = TruncateTooltip($"Bundle: {info}");
        }
        else
        {
            _bundleStatusMenuItem.Text = "Bundle: Empty";
            _notifyIcon.Text = "Stitcher — Bundle: Empty";
        }
    }

    private void StartBusyAnimation()
    {
        _statusResetTimer.Stop();
        _currentFrameIndex = 0;
        _notifyIcon.Icon = _busyFrames[0];
        _notifyIcon.Text = "Stitcher — Working...";
        _animationTimer.Start();
    }

    private void AdvanceBusyAnimation()
    {
        _currentFrameIndex = (_currentFrameIndex + 1) % _busyFrames.Length;
        _notifyIcon.Icon = _busyFrames[_currentFrameIndex];
    }

    private void ResetToIdleState()
    {
        _statusResetTimer.Stop();
        _notifyIcon.Icon = _idleIcon;
        UpdateBundleMenuState();
    }
    /// <summary>
    /// Executes an incoming batch request received from the Named Pipe server.
    /// </summary>
    private async void ProcessIncomingCommandAsync(PackBatchRequest request)
    {
        try
        {
            var currentSettings = AppSettings.Load();

            switch (request.Command)
            {
                case PackCommandType.ImmediateClipboard:
                    await PackPathsAsync(request.Paths, currentSettings, toFile: false, clearBundleAfter: false);
                    break;

                case PackCommandType.ImmediateFile:
                    await PackPathsAsync(request.Paths, currentSettings, toFile: true, clearBundleAfter: false);
                    break;

                case PackCommandType.BundleAdd:
                    int added = await Task.Run(() => _bundle.AddPaths(request.Paths, currentSettings));
                    _animationTimer.Stop();

                    if (added == 0)
                    {
                        ResetToIdleState();
                        NotifyUser("Nothing Added", "Selected files are already in the bundle or unsupported.", ToolTipIcon.Warning);
                    }
                    else
                    {
                        var summary = _bundle.GetSummary();
                        _notifyIcon.Icon = _successIcon;
                        _statusResetTimer.Start();
                        NotifyUser(
                            $"Added {added} file(s) to Bundle",
                            $"Total in bundle: {summary.FileCount} files (~{summary.EstimatedTokens:N0} tokens)",
                            ToolTipIcon.Info
                        );
                    }
                    break;

                case PackCommandType.BundleCopy:
                    ExecuteBundlePack(toFile: false);
                    break;

                case PackCommandType.BundleSave:
                    ExecuteBundlePack(toFile: true);
                    break;

                case PackCommandType.BundleClear:
                    _animationTimer.Stop();
                    ClearBundleWithFeedback();
                    break;
            }
        }
        catch (Exception ex)
        {
            _animationTimer.Stop();
            ResetToIdleState();
            MessageBox.Show($"Error while processing command:\n{ex.Message}", "Stitcher — Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void ExecuteBundlePack(bool toFile)
    {
        var files = _bundle.GetAllFiles();
        if (files.Count == 0)
        {
            _animationTimer.Stop();
            ResetToIdleState();
            NotifyUser("Bundle is Empty", "Add files or folders to the bundle first.", ToolTipIcon.Warning);
            return;
        }

        StartBusyAnimation();
        var currentSettings = AppSettings.Load();
        await PackFileListAsync(files, currentSettings, toFile, clearBundleAfter: true);
    }

    private async Task PackPathsAsync(IReadOnlyList<string> paths, AppSettings currentSettings, bool toFile, bool clearBundleAfter)
    {
        var builder = new ContextBuilder(currentSettings);
        var result = await Task.Run(() => builder.BuildFromSelection(paths));
        await HandlePackResultAsync(result, currentSettings, toFile, clearBundleAfter);
    }

    private async Task PackFileListAsync(IReadOnlyList<string> orderedFiles, AppSettings currentSettings, bool toFile, bool clearBundleAfter)
    {
        var builder = new ContextBuilder(currentSettings);
        var result = await Task.Run(() => builder.BuildFromFileList(orderedFiles));
        await HandlePackResultAsync(result, currentSettings, toFile, clearBundleAfter);
    }

    /// <summary>
    /// Outputs the packed context either to the system clipboard or via a SaveFileDialog.
    /// </summary>
    private async Task HandlePackResultAsync(PackResult result, AppSettings currentSettings, bool toFile, bool clearBundleAfter)
    {
        _animationTimer.Stop();

        if (result.FileCount == 0)
        {
            ResetToIdleState();
            NotifyUser("No Matching Files", "No allowed text or code files were found.", ToolTipIcon.Warning);
            return;
        }

        string summary = $"{result.FileCount} files | {ContextBuilder.FormatSize(result.TotalBytes)} | ~{result.EstimatedTokens:N0} tokens";

        if (!toFile)
        {
            _lastSavedFilePath = null;
            Clipboard.SetText(result.Content);

            if (clearBundleAfter)
                _bundle.Clear();

            _notifyIcon.Icon = _successIcon;
            _notifyIcon.Text = TruncateTooltip($"Copied: {summary}");
            _statusResetTimer.Start();

            NotifyUser("Copied to Clipboard", summary, ToolTipIcon.Info);
        }
        else
        {
            string initialDir = !string.IsNullOrWhiteSpace(currentSettings.DefaultSaveDirectory) && Directory.Exists(currentSettings.DefaultSaveDirectory)
                ? currentSettings.DefaultSaveDirectory
                : result.CommonRootDirectory;

            using var sfd = new SaveFileDialog
            {
                Title = "Save Packed Context",
                FileName = currentSettings.BuildDefaultFileName(),
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                InitialDirectory = initialDir
            };

            // Anchor SaveFileDialog to the active Explorer window so it opens in the foreground
            IntPtr explorerHandle = GetForegroundWindow();
            var dialogResult = explorerHandle != IntPtr.Zero
                ? sfd.ShowDialog(NativeWindow.FromHandle(explorerHandle))
                : sfd.ShowDialog();

            if (dialogResult == DialogResult.OK)
            {
                await File.WriteAllTextAsync(sfd.FileName, result.Content, Encoding.UTF8);
                _lastSavedFilePath = sfd.FileName;

                if (clearBundleAfter)
                    _bundle.Clear();

                _notifyIcon.Icon = _successIcon;
                _notifyIcon.Text = TruncateTooltip($"Saved: {summary}");
                _statusResetTimer.Start();

                NotifyUser(
                    "Saved to File (Click to reveal)",
                    $"{Path.GetFileName(sfd.FileName)} ({summary})",
                    ToolTipIcon.Info
                );
            }
            else
            {
                ResetToIdleState();
            }
        }
    }

    private void ClearBundleWithFeedback()
    {
        if (_bundle.IsEmpty)
        {
            ResetToIdleState();
            return;
        }

        _bundle.Clear();
        ResetToIdleState();
        NotifyUser("Bundle Cleared", "All staged files have been removed from the bundle.", ToolTipIcon.Info);
    }

    private void NotifyUser(string title, string message, ToolTipIcon icon)
    {
        if (!_settings.ShowNotifications) return;

        if (_settings.MinimalNotification)
        {
            string compactText = $"{title}: {message}";
            Action? clickAction = !string.IsNullOrEmpty(_lastSavedFilePath)
                ? () => RevealFileInExplorer(_lastSavedFilePath)
                : null;

            MinimalToastForm.ShowToast(compactText, clickAction);
        }
        else
        {
            _notifyIcon.ShowBalloonTip(3000, title, message, icon);
        }
    }

    private static void RevealFileInExplorer(string? filePath)
    {
        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            string args = string.Concat("/select,\"", filePath, "\"");
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = args,
                UseShellExecute = true
            });
        }
    }

    private static void OpenSettingsFile()
    {
        string path = AppSettings.GetConfigFilePath();
        if (!File.Exists(path))
            new AppSettings().Save();

        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    /// <summary>
    /// Ensures NotifyIcon tooltip text stays within Windows' 63-character limit.
    /// </summary>
    private static string TruncateTooltip(string text) =>
        text.Length <= 63 ? text : string.Concat(text.AsSpan(0, 60), "...");

    private void RunOnUiThread(Action action)
    {
        if (_uiInvoker.InvokeRequired)
            _uiInvoker.BeginInvoke(action);
        else
            action();
    }

    private void ExitApplication()
    {
        _animationTimer.Stop();
        _statusResetTimer.Stop();
        _ipcServer.Dispose();

        if (_settings.RemoveMenuOnExit)
            ShellMenuRegistrar.Unregister();

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _idleIcon.Dispose();
        _successIcon.Dispose();
        foreach (var frame in _busyFrames) frame.Dispose();
        _uiInvoker.Dispose();

        Application.Exit();
    }
}
