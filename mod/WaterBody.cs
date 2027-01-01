using System;
using System.Collections.Generic;
using System.Linq;

namespace Wildwood;

public enum WaterKind
{
    /// <summary>Small water with a bank on all sides.</summary>
    Pond,

    /// <summary>Wide water, too large to see all of it from one chunk.</summary>
    Lake,

    /// <summary>Long water that is at most 5 blocks wide on average. A player jumps or wades across.</summary>
    Creek,

    /// <summary>Long water that is 6 to 16 blocks wide on average.</summary>
    River,
}

/// <summary>
/// Connected water around a chunk. It tells ponds, lakes, creeks and rivers apart, and decides which of them
/// get a log across. WaterPlan decides what lies in them. This file only does the math, so that it can be tested without the game.
/// </summary>
/// <param name="Columns">All columns with water that could be seen.</param>
public sealed record WaterBody(WaterKind Kind, HashSet<(int X, int Z)> Columns)
{
    private const int ChunkSize = 32;

    // The part of the world that one chunk can see: itself and the 8 chunks around it.
    private const int FirstVisible = -ChunkSize;
    private const int VisibleSize = 3 * ChunkSize;

    // A pond is at most as large as a chunk. So every chunk that touches a pond sees all of it.
    private const int LargestPond = ChunkSize;

    // Longer water is a creek, a river or a lake, depending on its mean width: columns divided by length.
    private const int WidestCreek = 5;
    private const int WidestRiver = 16;

    // Smaller water is a puddle, and gets nothing.
    public const int SmallestPond = 12;

    public static readonly (int X, int Z)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    // See MonolithSites.GetRandomNumber.
    private const int PondLogQuestion = 602;
    private const int RiverLogQuestion = 603;

    // Shares in 1/1000 with the normal settings: ponds, and chunks at a creek or river, that may get a log
    // across. Many of them have no good place, so there are fewer logs than that.
    private const int PondsWithLog = 33;
    private const int CreekChunksWithLog = 40;
    private const int RiverChunksWithLog = 200;

    /// <summary>The first column in the order of x and z. It is the same for all chunks at a pond.</summary>
    public (int X, int Z) FirstColumn { get; } = Columns.Min();

    /// <summary>
    /// True for creeks and rivers. A step or a rock can cut a short piece off a creek, and that counts as a
    /// pond for the logs across. Where it is narrow, loose wood gets washed away there too.
    /// </summary>
    public bool IsRunning { get; } = Kind is WaterKind.Creek or WaterKind.River || (Kind == WaterKind.Pond && IsPieceOfCreek(Columns));

    private static bool IsPieceOfCreek(HashSet<(int X, int Z)> columns)
    {
        const int shortestPiece = 14;
        int length = GetLength(columns);
        return length >= shortestPiece && columns.Count <= length * WidestCreek;
    }

    private static int GetLength(ICollection<(int X, int Z)> columns)
    {
        return Math.Max(
            columns.Max(column => column.X) - columns.Min(column => column.X),
            columns.Max(column => column.Z) - columns.Min(column => column.Z)) + 1;
    }

    /// <summary>Finds all water that touches a chunk.</summary>
    /// <param name="startX">The first column of the chunk.</param>
    /// <param name="startZ">The first column of the chunk.</param>
    public static List<WaterBody> FindAll(int startX, int startZ, Func<int, int, bool> hasWater)
    {
        List<WaterBody> bodies = new List<WaterBody>();
        bool[] isKnown = new bool[VisibleSize * VisibleSize];
        for (int x = startX; x < startX + ChunkSize; x++)
        {
            for (int z = startZ; z < startZ + ChunkSize; z++)
            {
                if (!isKnown[(x - startX - FirstVisible) * VisibleSize + z - startZ - FirstVisible] && hasWater(x, z))
                {
                    bodies.Add(Follow(startX + FirstVisible, startZ + FirstVisible, (x, z), hasWater, isKnown));
                }
            }
        }

        return bodies;
    }

    /// <param name="isKnown">Columns that need no second look. A lake has thousands of them.</param>
    private static WaterBody Follow(int firstX, int firstZ, (int X, int Z) start, Func<int, int, bool> hasWater, bool[] isKnown)
    {
        List<(int X, int Z)> columns = new List<(int X, int Z)> { start };
        isKnown[(start.X - firstX) * VisibleSize + start.Z - firstZ] = true;
        bool isCutOff = false;
        for (int number = 0; number < columns.Count; number++)
        {
            foreach ((int stepX, int stepZ) in Sides)
            {
                (int X, int Z) next = (columns[number].X + stepX, columns[number].Z + stepZ);
                bool isVisible = next.X >= firstX && next.X < firstX + VisibleSize && next.Z >= firstZ && next.Z < firstZ + VisibleSize;
                isCutOff |= !isVisible;
                int index = (next.X - firstX) * VisibleSize + next.Z - firstZ;
                if (!isVisible || isKnown[index])
                {
                    continue;
                }

                isKnown[index] = true;
                if (hasWater(next.X, next.Z))
                {
                    columns.Add(next);
                }
            }
        }

        int length = GetLength(columns);
        WaterKind kind = WaterKind.Lake;
        if (!isCutOff && length <= LargestPond)
        {
            kind = WaterKind.Pond;
        }
        else if (columns.Count <= length * WidestCreek)
        {
            kind = WaterKind.Creek;
        }
        else if (columns.Count <= length * WidestRiver)
        {
            kind = WaterKind.River;
        }

        return new WaterBody(kind, new HashSet<(int X, int Z)>(columns));
    }

    /// <summary>How wide the water is at one of its columns, across its narrower direction.</summary>
    /// <param name="largest">Stops counting here.</param>
    public int GetWidth(int x, int z, int largest)
    {
        int CountAlong(int stepX, int stepZ)
        {
            int count = 0;
            while (count < largest && Columns.Contains((x + (count + 1) * stepX, z + (count + 1) * stepZ)))
            {
                count++;
            }

            return count;
        }

        int width = 1 + Math.Min(CountAlong(1, 0) + CountAlong(-1, 0), CountAlong(0, 1) + CountAlong(0, -1));

        // Water that runs diagonally is narrower than its rows and lines.
        int diagonal = 1 + Math.Min(CountAlong(1, 1) + CountAlong(-1, -1), CountAlong(1, -1) + CountAlong(-1, 1));
        return Math.Min(Math.Min(width, (int)Math.Ceiling(1.41 * diagonal)), largest);
    }

    /// <summary>
    /// True if this chunk may put something into the water or across it. A pond belongs to a single chunk.
    /// Without this, each chunk that touches a pond would have its own try.
    /// </summary>
    public bool BelongsTo(int startX, int startZ)
    {
        return Kind != WaterKind.Pond
            || (FirstColumn.X >= startX && FirstColumn.X < startX + ChunkSize
                && FirstColumn.Z >= startZ && FirstColumn.Z < startZ + ChunkSize);
    }

    /// <summary>True if this chunk may lay a log across the water. Never over a lake, and very rarely over a pond.</summary>
    /// <param name="amount">From the settings: one for rivers, one for all other water. 1 is normal.</param>
    public bool GetsLogAcross(long worldSeed, int startX, int startZ, double amount)
    {
        return Kind switch
        {
            WaterKind.Pond => Columns.Count >= SmallestPond
                && BelongsTo(startX, startZ)
                && MonolithSites.GetRandomNumber(worldSeed, FirstColumn.X, FirstColumn.Z, PondLogQuestion) % 1000 < PondsWithLog * amount,
            WaterKind.Creek => MonolithSites.GetRandomNumber(worldSeed, startX, startZ, RiverLogQuestion) % 1000 < CreekChunksWithLog * amount,
            WaterKind.River => MayCrossRiver(worldSeed, startX, startZ, amount),
            _ => false,
        };
    }

    /// <summary>The same for a river at the bottom of a ravine.</summary>
    public static bool MayCrossRiver(long worldSeed, int startX, int startZ, double amount)
    {
        return MonolithSites.GetRandomNumber(worldSeed, startX, startZ, RiverLogQuestion) % 1000 < RiverChunksWithLog * amount;
    }
}
