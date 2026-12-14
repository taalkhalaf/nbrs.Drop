using System.IO;
using nbrs.Drop.Core.Ipc;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Stores only the last organizational operation's file moves in memory for one-click Quick Undo.
/// </summary>
public sealed class UndoService
{
    private List<FileMoveRecord> _lastMoves = new();
    private string? _rootDirectory;
    private string _operationLabel = string.Empty;

    public bool CanUndo => _lastMoves.Count > 0;
    public string OperationLabel => _operationLabel;

    public void Record(string operationLabel, IReadOnlyList<FileMoveRecord> moves, string? rootDirectory = null)
    {
        _lastMoves = moves.ToList();
        _operationLabel = operationLabel;
        _rootDirectory = rootDirectory;
    }

    public int UndoLast()
    {
        if (_lastMoves.Count == 0)
        {
            return 0;
        }

        var restoredCount = 0;
        var createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var move in _lastMoves)
        {
            if (File.Exists(move.TargetPath) && !File.Exists(move.SourcePath))
            {
                var sourceDir = Path.GetDirectoryName(move.SourcePath);
                if (!string.IsNullOrEmpty(sourceDir))
                {
                    Directory.CreateDirectory(sourceDir);
                }

                var targetDir = Path.GetDirectoryName(move.TargetPath);
                if (!string.IsNullOrEmpty(targetDir))
                {
                    createdDirs.Add(targetDir);
                }

                File.Move(move.TargetPath, move.SourcePath);
                restoredCount++;
            }
        }

        // Clean up empty folders created by SortFolder
        foreach (var dir in createdDirs.OrderByDescending(d => d.Length))
        {
            if (!string.IsNullOrEmpty(_rootDirectory) &&
                string.Equals(dir.TrimEnd('\\', '/'), _rootDirectory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                }
            }
            catch
            {
                // Ignore cleanup errors
            }
        }

        _lastMoves.Clear();
        _operationLabel = string.Empty;
        _rootDirectory = null;
        return restoredCount;
    }
}
