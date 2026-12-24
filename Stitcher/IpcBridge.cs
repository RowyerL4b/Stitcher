using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace Stitcher;

/// <summary>
/// Supported operations dispatched from Windows Explorer context menu invocations.
/// </summary>
public enum PackCommandType
{
    ImmediateClipboard,
    ImmediateFile,
    BundleAdd,
    BundleCopy,
    BundleSave,
    BundleClear
}

/// <summary>
/// Represents a consolidated batch of paths collected within a single Explorer multi-select action.
/// </summary>
public sealed record PackBatchRequest(PackCommandType Command, IReadOnlyList<string> Paths);

/// <summary>
/// Named pipe client used by short-lived Explorer CLI processes to forward commands to the tray service.
/// </summary>
public static class IpcClient
{
    public const string PipeName = "Stitcher_IPC_Pipe_v1";

    /// <summary>
    /// Sends a command to the active tray server, automatically spawning the background process if not running.
    /// </summary>
    public static bool SendToTrayServer(PackCommandType command, string targetPath = "")
    {
        if (TrySendMessage(command, targetPath, timeoutMs: 150))
            return true;

        string? exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(exePath)) return false;

        // Auto-start the background tray instance if it is not yet running
        Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = "--background",
            UseShellExecute = false
        });

        // Poll until the named pipe server is ready to accept connections
        for (int attempt = 0; attempt < 40; attempt++)
        {
            Thread.Sleep(100);
            if (TrySendMessage(command, targetPath, timeoutMs: 200))
                return true;
        }

        return false;
    }

    private static bool TrySendMessage(PackCommandType command, string targetPath, int timeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);

            using var writer = new StreamWriter(client, Encoding.UTF8);
            writer.WriteLine($"{command}|{targetPath}");
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Asynchronous Named Pipe server that aggregates rapid Explorer multi-select invocations into a single batch.
/// </summary>
public sealed class IpcServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentQueue<(PackCommandType Command, string Path)> _incomingQueue = new();
    private readonly object _debounceLock = new();
    private CancellationTokenSource? _debounceCts;

    public event Action? ActivityStarted;
    public event Action<PackBatchRequest>? BatchReady;

    public void Start()
    {
        Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    IpcClient.PipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous
                );

                await server.WaitForConnectionAsync(token);

                using var reader = new StreamReader(server, Encoding.UTF8);
                string? line = await reader.ReadLineAsync(token);

                if (!string.IsNullOrWhiteSpace(line))
                    EnqueueRawMessage(line);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(50, token);
            }
        }
    }

    private void EnqueueRawMessage(string raw)
    {
        int sepIndex = raw.IndexOf('|');
        if (sepIndex <= 0) return;

        string cmdStr = raw[..sepIndex];
        string path = raw[(sepIndex + 1)..].Trim('"');

        if (!Enum.TryParse<PackCommandType>(cmdStr, ignoreCase: true, out var command))
            return;

        bool isFirstInBurst = _incomingQueue.IsEmpty;
        _incomingQueue.Enqueue((command, path));

        if (isFirstInBurst)
            ActivityStarted?.Invoke();

        // Windows Explorer spawns one process per selected item; debounce to group them into one batch
        ResetDebounceTimer();
    }

    private void ResetDebounceTimer()
    {
        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            var token = _debounceCts.Token;

            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(250, token);
                    FlushBatch();
                }
                catch (OperationCanceledException) { }
            }, token);
        }
    }

    private void FlushBatch()
    {
        var paths = new List<string>();
        PackCommandType finalCommand = PackCommandType.ImmediateClipboard;

        while (_incomingQueue.TryDequeue(out var item))
        {
            finalCommand = item.Command;
            if (!string.IsNullOrWhiteSpace(item.Path))
                paths.Add(item.Path);
        }

        BatchReady?.Invoke(new PackBatchRequest(finalCommand, paths));
    }

    public void Dispose()
    {
        _cts.Cancel();
        _debounceCts?.Cancel();
        _cts.Dispose();
    }
}
