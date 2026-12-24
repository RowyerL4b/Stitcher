using System.Text;

namespace Stitcher;

/// <summary>
/// Represents the output of a context packing operation, including metrics and combined text.
/// </summary>
public sealed record PackResult(
    string Content,
    int FileCount,
    long TotalBytes,
    long EstimatedTokens,
    string CommonRootDirectory
);

/// <summary>
/// Collects, filters, and concatenates source files into a single LLM-ready text document.
/// </summary>
public sealed class ContextBuilder(AppSettings settings)
{
    private readonly HashSet<string> _ignoredDirs = new(settings.IgnoredDirectories, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _allowedExt = new(settings.AllowedExtensions, StringComparer.OrdinalIgnoreCase);

    public bool IsDirectoryIgnored(string dirName) => _ignoredDirs.Contains(dirName);
    public bool IsExtensionAllowed(string extension) => _allowedExt.Contains(extension);

    /// <summary>
    /// Recursively collects allowed files from a mixed list of file and directory paths and builds the output.
    /// </summary>
    public PackResult BuildFromSelection(IEnumerable<string> selectedPaths)
    {
        var collectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in selectedPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            string fullPath = Path.GetFullPath(rawPath.Trim('"'));

            if (File.Exists(fullPath))
            {
                if (IsExtensionAllowed(Path.GetExtension(fullPath)))
                    collectedFiles.Add(fullPath);
            }
            else if (Directory.Exists(fullPath))
            {
                CollectDirectoryFiles(new DirectoryInfo(fullPath), collectedFiles);
            }
        }

        return BuildFromFileList(collectedFiles.OrderBy(f => f).ToList());
    }

    /// <summary>
    /// Formats a pre-ordered list of file paths into a unified document with a directory structure header.
    /// </summary>
    public PackResult BuildFromFileList(IReadOnlyList<string> orderedFiles)
    {
        var existingFiles = orderedFiles.Where(File.Exists).ToList();
        if (existingFiles.Count == 0)
            return new PackResult(string.Empty, 0, 0, 0, string.Empty);

        string commonRoot = ResolveCommonRoot(existingFiles);
        var sb = new StringBuilder();

        // Write overview tree of relative paths
        sb.AppendLine("=== PROJECT STRUCTURE ===");
        foreach (var file in existingFiles)
            sb.AppendLine(Path.GetRelativePath(commonRoot, file));
        sb.AppendLine();

        long totalBytes = 0;

        // Append each file's relative header and UTF-8 content
        foreach (var file in existingFiles)
        {
            var info = new FileInfo(file);
            totalBytes += info.Length;

            string relPath = Path.GetRelativePath(commonRoot, file);
            sb.AppendLine($"=== FILE: {relPath} ===");
            sb.AppendLine(File.ReadAllText(file, Encoding.UTF8));
            sb.AppendLine();
        }

        string content = sb.ToString();
        // Approximate LLM token count using the standard ~4 characters per token heuristic
        long estimatedTokens = content.Length / 4;

        return new PackResult(content, existingFiles.Count, totalBytes, estimatedTokens, commonRoot);
    }

    private void CollectDirectoryFiles(DirectoryInfo dir, HashSet<string> result)
    {
        if (IsDirectoryIgnored(dir.Name)) return;

        try
        {
            foreach (var file in dir.GetFiles())
            {
                if (IsExtensionAllowed(file.Extension))
                    result.Add(file.FullName);
            }

            foreach (var subDir in dir.GetDirectories())
                CollectDirectoryFiles(subDir, result);
        }
        catch (UnauthorizedAccessException)
        {
            // Skip protected system folders without interrupting traversal
        }
    }

    /// <summary>
    /// Computes the deepest shared ancestor directory across all selected file paths.
    /// </summary>
    private static string ResolveCommonRoot(IReadOnlyList<string> filePaths)
    {
        string? firstDir = Path.GetDirectoryName(filePaths[0]);
        if (string.IsNullOrEmpty(firstDir)) return string.Empty;

        if (filePaths.Count == 1)
            return firstDir;

        var commonParts = firstDir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToList();

        for (int i = 1; i < filePaths.Count; i++)
        {
            string? dir = Path.GetDirectoryName(filePaths[i]);
            if (string.IsNullOrEmpty(dir)) continue;

            var parts = dir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int matchCount = 0;
            int maxCheck = Math.Min(commonParts.Count, parts.Length);

            while (matchCount < maxCheck && string.Equals(commonParts[matchCount], parts[matchCount], StringComparison.OrdinalIgnoreCase))
                matchCount++;

            if (matchCount < commonParts.Count)
                commonParts.RemoveRange(matchCount, commonParts.Count - matchCount);
        }

        if (commonParts.Count == 0)
            return firstDir;

        string root = string.Join(Path.DirectorySeparatorChar, commonParts);
        if (root.EndsWith(':'))
            root += Path.DirectorySeparatorChar;

        return root;
    }

    /// <summary>
    /// Formats a byte count into a human-readable string (B, KB, or MB).
    /// </summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / (1024.0 * 1024.0):F2} MB"
    };
}
