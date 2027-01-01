using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Decides which chunks may get a monolith. The world is divided into large squares, and each square
/// has exactly one candidate. It depends only on the seed of the world, never on the order in which
/// players discover the land. So anybody who knows the seed can calculate all candidates.
/// Whether a stone really stands there also depends on the forest and the ground.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class MonolithSites
{
    // The game stores the world in columns of 32 x 32 blocks, called chunks.
    private const int ChunkSize = 32;

    // Size of one square: 35 chunks are 1120 blocks.
    private const int SquareSize = 35;

    // The candidate lies in the first 13 chunks of its square, in both directions. So two of them are
    // at least 35 - 12 = 23 chunks apart, which is 736 blocks.
    private const int ChoicesPerSquare = 13;

    // Inside its chunk, a stone may move this many blocks away from the middle to find a good place.
    // With 8, the stone and the checked ground around it (7 blocks) still fit into the chunk.
    public const int LargestShift = 8;

    // Two stones are never closer than this, even if both move towards each other.
    public const int SmallestDistance = (SquareSize - ChoicesPerSquare + 1) * ChunkSize - 2 * LargestShift;

    // Normally, one in this many monoliths carries a little tree. The settings can change the share.
    private const int OneTreeIn = 2;

    /// <summary>True if this chunk is the candidate of its square.</summary>
    public static bool IsCandidate(long worldSeed, int chunkX, int chunkZ)
    {
        int squareX = chunkX / SquareSize;
        int squareZ = chunkZ / SquareSize;
        return GetCandidate(worldSeed, squareX, squareZ) == (chunkX, chunkZ);
    }

    /// <summary>Returns the chunk that is the candidate of a square.</summary>
    public static (int ChunkX, int ChunkZ) GetCandidate(long worldSeed, int squareX, int squareZ)
    {
        int offsetX = GetRandomNumber(worldSeed, squareX, squareZ, 1) % ChoicesPerSquare;
        int offsetZ = GetRandomNumber(worldSeed, squareX, squareZ, 2) % ChoicesPerSquare;
        return (squareX * SquareSize + offsetX, squareZ * SquareSize + offsetZ);
    }

    /// <summary>True if the monolith of this chunk carries a little tree.</summary>
    /// <param name="share">The share of the monoliths with a tree, from 0 to 1.</param>
    public static bool HasTree(long worldSeed, int chunkX, int chunkZ, double share = WildwoodConfig.NormalTreeShare)
    {
        return Shares.IsChosen(GetRandomNumber(worldSeed, chunkX, chunkZ, 3), OneTreeIn, share);
    }

    /// <summary>A starting number for the shape of the monolith of this chunk.</summary>
    public static int GetShapeSeed(long worldSeed, int chunkX, int chunkZ)
    {
        return GetRandomNumber(worldSeed, chunkX, chunkZ, 4);
    }

    /// <summary>
    /// Lists all candidates near a position, the nearest first. The positions are the middles of the
    /// chunks, so the real stone can stand a few blocks beside them.
    /// </summary>
    public static List<(int X, int Z)> FindNear(long worldSeed, int x, int z, int distance)
    {
        const int squareInBlocks = SquareSize * ChunkSize;
        List<(int X, int Z)> positions = new List<(int X, int Z)>();
        int firstSquareX = Math.Max(0, x - distance) / squareInBlocks;
        int firstSquareZ = Math.Max(0, z - distance) / squareInBlocks;
        for (int squareX = firstSquareX; squareX <= (x + distance) / squareInBlocks; squareX++)
        {
            for (int squareZ = firstSquareZ; squareZ <= (z + distance) / squareInBlocks; squareZ++)
            {
                (int chunkX, int chunkZ) = GetCandidate(worldSeed, squareX, squareZ);
                int middleX = chunkX * ChunkSize + ChunkSize / 2;
                int middleZ = chunkZ * ChunkSize + ChunkSize / 2;
                if (GetDistance(middleX, middleZ, x, z) <= distance)
                {
                    positions.Add((middleX, middleZ));
                }
            }
        }

        positions.Sort((first, second) => GetDistance(first.X, first.Z, x, z).CompareTo(GetDistance(second.X, second.Z, x, z)));
        return positions;
    }

    private static double GetDistance(int x1, int z1, int x2, int z2)
    {
        double differenceX = x1 - x2;
        double differenceZ = z1 - z2;
        return Math.Sqrt(differenceX * differenceX + differenceZ * differenceZ);
    }

    /// <summary>
    /// Mixes the seed, a position and the number of the question into one number that looks random and
    /// is never negative. The same input always gives the same result, on every computer.
    /// </summary>
    internal static int GetRandomNumber(long worldSeed, int x, int z, int question)
    {
        // "unchecked" allows the numbers to get too large and start again from the other end.
        unchecked
        {
            ulong hash = (ulong)worldSeed * 0x9E3779B97F4A7C15UL;
            foreach (int number in new[] { x, z, question })
            {
                hash = (hash ^ (uint)number) * 0xBF58476D1CE4E5B9UL;
                hash ^= hash >> 31;
            }

            return (int)(hash & 0x7FFFFFFF);
        }
    }
}
