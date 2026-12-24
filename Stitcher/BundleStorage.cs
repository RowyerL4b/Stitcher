namespace Stitcher;

/// <summary>
/// Summarizes the current state of staged files in the bundle.
/// </summary>
public sealed record BundleSummary(int FileCount, long TotalBytes, long EstimatedTokens);

/// <summary>
/// Thread-safe storage for staging files across multiple Windows Explorer selections before packing.
/// </summary>
public sealed class BundleStorage
{
    private readonly object _lock = new();
    private readonly HashSet<string> _stagedPaths = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    /// <summary>
    /// Expands the provided file and directory paths and stages unique allowed files.
    /// </summary>
    public int AddPaths(IEnumerable<string> paths, AppSettings settings)
    {
        var builder = new ContextBuilder(settings);
        int addedCount = 0;

        lock (_lock)
        {
            foreach (var rawPath in paths)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) continue;
                string fullPath = Path.GetFullPath(rawPath.Trim('"'));

                if (File.Exists(fullPath))
                {
                    if (builder.IsExtensionAllowed(Path.GetExtension(fullPath)) && _stagedPaths.Add(fullPath))
                        addedCount++;
                }
                else if (Directory.Exists(fullPath))
                {
                    addedCount += CollectDirectoryFiles(new DirectoryInfo(fullPath), builder);
                }
            }
        }

        if (addedCount > 0)
            Changed?.Invoke();

        return addedCount;
    }

    private int CollectDirectoryFiles(DirectoryInfo dir, ContextBuilder builder)
    {
        if (builder.IsDirectoryIgnored(dir.Name)) return 0;

        int count = 0;
        try
        {
            foreach (var file in dir.GetFiles())
            {
                if (builder.IsExtensionAllowed(file.Extension) && _stagedPaths.Add(file.FullName))
                    count++;
            }

            foreach (var subDir in dir.GetDirectories())
                count += CollectDirectoryFiles(subDir, builder);
        }
        catch (UnauthorizedAccessException)
        {
            // Skip protected folders
        }

        return count;
    }

    /// <summary>
    /// Returns a sorted snapshot of existing staged file paths, pruning any deleted files.
    /// </summary>
    public IReadOnlyList<string> GetAllFiles()
    {
        lock (_lock)
        {
            _stagedPaths.RemoveWhere(p => !File.Exists(p));
            return _stagedPaths.OrderBy(p => p).ToList();
        }
    }

    /// <summary>
    /// Calculates total file count, byte size, and estimated token count for all staged files.
    /// </summary>
    public BundleSummary GetSummary()
    {
        lock (_lock)
        {
            _stagedPaths.RemoveWhere(p => !File.Exists(p));
            if (_stagedPaths.Count == 0)
                return new BundleSummary(0, 0, 0);

            long totalBytes = 0;
            foreach (var file in _stagedPaths)
            {
                try
                {
                    totalBytes += new FileInfo(file).Length;
                }
                catch
                {
                    // Ignore inaccessible files
                }
            }

            return new BundleSummary(_stagedPaths.Count, totalBytes, totalBytes / 4);
        }
    }

    public bool IsEmpty
    {
        get
        {
            lock (_lock)
            {
                _stagedPaths.RemoveWhere(p => !File.Exists(p));
                return _stagedPaths.Count == 0;
            }
        }
    }

    /// <summary>
    /// Removes all staged files from the bundle.
    /// </summary>
    public void Clear()
    {
        bool hadItems;
        lock (_lock)
        {
            hadItems = _stagedPaths.Count > 0;
            _stagedPaths.Clear();
        }

        if (hadItems)
            Changed?.Invoke();
    }
}
