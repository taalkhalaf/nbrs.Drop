using System.Collections.ObjectModel;
using System.IO;
using nbrs.Drop.Core.Ipc;

namespace nbrs.Drop.App.Services;

/// <summary>
/// Stores files temporarily across multiple drag-and-drop gestures for batch operations.
/// </summary>
public sealed class HoldShelfService
{
    public ObservableCollection<string> Items { get; } = new();

    public int Count => Items.Count;
    public bool HasItems => Items.Count > 0;

    public bool AllPdfs =>
        Items.Count > 0 &&
        Items.All(p => string.Equals(Path.GetExtension(p), ".pdf", StringComparison.OrdinalIgnoreCase));

    public void AddItems(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (!Items.Any(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)))
            {
                Items.Add(path);
            }
        }
    }

    public void RemoveItem(string path)
    {
        var match = Items.FirstOrDefault(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            Items.Remove(match);
            ClipboardHelper.TryDeleteTempFile(match);
        }
    }

    public void MoveItem(int oldIndex, int newIndex)
    {
        if (oldIndex >= 0 && oldIndex < Items.Count && newIndex >= 0 && newIndex < Items.Count && oldIndex != newIndex)
        {
            Items.Move(oldIndex, newIndex);
        }
    }

    public void UpdatePaths(IReadOnlyList<FileMoveRecord> moves)
    {
        foreach (var move in moves)
        {
            for (var i = 0; i < Items.Count; i++)
            {
                if (string.Equals(Items[i], move.SourcePath, StringComparison.OrdinalIgnoreCase))
                {
                    Items[i] = move.TargetPath;
                }
            }
        }
    }

    public void Clear()
    {
        var toDelete = Items.ToList();
        Items.Clear();
        foreach (var path in toDelete)
        {
            ClipboardHelper.TryDeleteTempFile(path);
        }
    }
}
