using System;
using System.Collections.Generic;
using System.Linq;

namespace Rise.App.Player;

// The ordered list of files to play, the current position and the shuffle order. Holds no UI or playback state.
internal sealed class PlaybackQueue
{
    private readonly List<string> files = new();
    private readonly List<int> shuffleOrder = new();
    private int shufflePosition;

    public IReadOnlyList<string> Files => files;
    public int Count => files.Count;
    public int Index { get; set; }
    public string Current => files[Index];
    public bool HasMultiple => files.Count > 1;

    public int ShufflePosition
    {
        get => shufflePosition;
        set => shufflePosition = value;
    }

    public int ShuffleCount => shuffleOrder.Count;

    public int ShuffledIndexAt(int position) => shuffleOrder[position];

    // The order in which tracks play: the shuffle order when shuffling and it matches the list, otherwise list order.
    public IEnumerable<int> PlaybackOrder(bool shuffling) =>
        shuffling && shuffleOrder.Count == files.Count ? shuffleOrder : Enumerable.Range(0, files.Count);

    // Replaces the whole list. Returns false when there is nothing to replace it with.
    public bool Replace(IReadOnlyList<string> paths, int index)
    {
        if (paths.Count == 0) return false;
        files.Clear();
        files.AddRange(paths);
        Index = Math.Clamp(index, 0, files.Count - 1);
        return true;
    }

    public void Insert(int at, IReadOnlyList<string> paths) => files.InsertRange(at, paths);

    public void Append(IReadOnlyList<string> paths) => files.AddRange(paths);

    public void RemoveAt(int position) => files.RemoveAt(position);

    public void Swap(int a, int b) => (files[a], files[b]) = (files[b], files[a]);

    public void Clear()
    {
        files.Clear();
        Index = 0;
        ResetShuffle();
    }

    public void ResetShuffle()
    {
        shuffleOrder.Clear();
        shufflePosition = 0;
    }

    // Shuffles every track, starting with the current one so it plays first.
    public void RebuildShuffle(int current)
    {
        shuffleOrder.Clear();
        if (files.Count == 0) return;
        shuffleOrder.Add(current);
        var remaining = Enumerable.Range(0, files.Count).Where(i => i != current).ToList();
        for (var i = remaining.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (remaining[i], remaining[j]) = (remaining[j], remaining[i]);
        }
        shuffleOrder.AddRange(remaining);
        shufflePosition = 0;
    }
}
