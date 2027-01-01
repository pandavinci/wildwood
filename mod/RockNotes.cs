using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Wildwood;

/// <summary>One column of a boulder or rock wall.</summary>
/// <param name="ColumnIndex">Position in the chunk: localZ * 32 + localX.</param>
/// <param name="Ground">Height of the ground the rock stands on.</param>
/// <param name="Top">Height of the highest rock block.</param>
/// <param name="IsWall">True for a rock wall, false for a boulder.</param>
public readonly record struct RockColumn(int ColumnIndex, int Ground, int Top, bool IsWall);

/// <summary>One column of open ground close to a rock.</summary>
/// <param name="ColumnIndex">Position in the chunk: localZ * 32 + localX.</param>
/// <param name="RockId">Block id of a large rock directly beside this column, or 0.</param>
public readonly record struct RockFoot(int ColumnIndex, int RockId);

/// <summary>
/// Notes about the rocks in one chunk. The rocks are built in an early generation step, but their
/// moss and plants must come in the last one. The notes are saved together with the chunk in
/// between, so they even survive a server restart.
/// </summary>
public class RockNotes
{
    private const string StorageKey = "wildwood-rocks";

    // Added to the position of columns that belong to a rock wall. A chunk has 32 x 32 columns, so the
    // real positions are always smaller. Notes of older versions don't use this, and stay readable.
    private const int WallMark = 1024;

    public List<RockColumn> Columns { get; } = new List<RockColumn>();
    public List<RockFoot> Feet { get; } = new List<RockFoot>();

    /// <summary>Stores the notes in the chunk as a plain list of numbers.</summary>
    public void Save(IMapChunk mapChunk)
    {
        if (Columns.Count == 0)
        {
            return;
        }

        // The first number says how many rock columns follow. The rest are the feet.
        List<int> numbers = new List<int> { Columns.Count };
        foreach (RockColumn column in Columns)
        {
            numbers.Add(column.ColumnIndex + (column.IsWall ? WallMark : 0));
            numbers.Add(column.Ground);
            numbers.Add(column.Top);
        }

        foreach (RockFoot foot in Feet)
        {
            numbers.Add(foot.ColumnIndex);
            numbers.Add(foot.RockId);
        }

        byte[] bytes = new byte[numbers.Count * sizeof(int)];
        Buffer.BlockCopy(numbers.ToArray(), 0, bytes, 0, bytes.Length);
        mapChunk.SetModdata(StorageKey, bytes);
    }

    /// <summary>Reads the notes of a chunk and deletes them there. Without notes, the lists are empty.</summary>
    public static RockNotes TakeFrom(IMapChunk mapChunk)
    {
        RockNotes notes = new RockNotes();
        byte[]? bytes = mapChunk.GetModdata(StorageKey);
        if (bytes == null || bytes.Length < sizeof(int))
        {
            return notes;
        }

        int[] numbers = new int[bytes.Length / sizeof(int)];
        Buffer.BlockCopy(bytes, 0, numbers, 0, numbers.Length * sizeof(int));
        mapChunk.RemoveModdata(StorageKey);

        int columnCount = numbers[0];
        int position = 1;
        for (int column = 0; column < columnCount; column++)
        {
            int markedIndex = numbers[position];
            notes.Columns.Add(new RockColumn(
                markedIndex % WallMark, numbers[position + 1], numbers[position + 2], markedIndex >= WallMark));
            position += 3;
        }

        while (position + 1 < numbers.Length)
        {
            notes.Feet.Add(new RockFoot(numbers[position], numbers[position + 1]));
            position += 2;
        }

        return notes;
    }
}
