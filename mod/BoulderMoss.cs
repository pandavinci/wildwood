using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Finds out where moss grows on the ground around boulders in open land. Only some boulders have it.
/// It also chooses the few boulders with mushrooms, and the ones without any moss.
/// The same seed always gives the same result. This file only does the math, so that it can be
/// tested without the game.
/// </summary>
public static class BoulderMoss
{
    // The game stores the world in columns of 32 x 32 blocks, called chunks.
    private const int ChunkSize = 32;

    // Normally, one in this many boulders has moss around it. The settings can change the share.
    private const int OneMossyBoulderIn = 3;

    // Normally, one in this many boulders has a group of mushrooms beside it.
    private const int OneBoulderWithMushroomsIn = 6;

    // Moss ends this many blocks away from the boulder.
    private const int MossReach = 4;

    /// <summary>
    /// Gives the strength of the moss for each column of a chunk, from 0 (none) to 1 (closed).
    /// </summary>
    /// <param name="rockColumns">Columns that carry rock, as localZ * 32 + localX.</param>
    /// <param name="chunkSeed">A number that belongs to this chunk.</param>
    /// <param name="share">The share of the boulders that have moss around them, from 0 to 1.</param>
    /// <param name="bareColumns">Columns of boulders without moss. They get none on the ground either.</param>
    public static float[] GetStrengths(
        IEnumerable<int> rockColumns,
        int chunkSeed,
        double share = WildwoodConfig.NormalMossyGroundShare,
        HashSet<int>? bareColumns = null)
    {
        float[] strengths = new float[ChunkSize * ChunkSize];
        foreach (List<int> boulder in FindBoulders(rockColumns))
        {
            // The first column is the smallest number, so it does not depend on the order.
            int boulderSeed = HashCodeFor(chunkSeed, boulder[0]);
            bool isMossy = Shares.IsChosen(boulderSeed, OneMossyBoulderIn, share);
            bool isBare = bareColumns != null && bareColumns.Contains(boulder[0]);
            if (isMossy && !isBare && !TouchesChunkBorder(boulder))
            {
                AddMossAround(boulder, strengths);
            }
        }

        return strengths;
    }

    /// <summary>Lists all columns of the boulders that have no moss on them.</summary>
    /// <param name="rockColumns">Columns that carry rock, as localZ * 32 + localX.</param>
    /// <param name="wallColumns">The ones that belong to a rock wall. Walls always keep their moss.</param>
    /// <param name="chunkSeed">A number that belongs to this chunk.</param>
    /// <param name="mossyShare">The share of the boulders with moss on them, from 0 to 1.</param>
    public static HashSet<int> GetBareColumns(IEnumerable<int> rockColumns, HashSet<int> wallColumns, int chunkSeed, double mossyShare)
    {
        // Another seed than for the moss on the ground, so that the two choices don't depend on each other.
        int bareSeed = HashCodeFor(chunkSeed, 9);
        HashSet<int> bareColumns = new HashSet<int>();
        foreach (List<int> boulder in FindBoulders(rockColumns))
        {
            bool isMossy = Shares.IsChosen(HashCodeFor(bareSeed, boulder[0]), 1, mossyShare);
            if (!isMossy && !wallColumns.Overlaps(boulder))
            {
                bareColumns.UnionWith(boulder);
            }
        }

        return bareColumns;
    }

    /// <summary>
    /// Chooses the few boulders with mushrooms, and one spot of open ground beside each of them.
    /// </summary>
    /// <param name="rockColumns">Columns that carry rock, as localZ * 32 + localX.</param>
    /// <param name="chunkSeed">A number that belongs to this chunk.</param>
    /// <param name="share">The share of the boulders with mushrooms, from 0 to 1.</param>
    /// <returns>The spots, as localZ * 32 + localX.</returns>
    public static List<int> GetMushroomSpots(IEnumerable<int> rockColumns, int chunkSeed, double share = WildwoodConfig.NormalMushroomShare)
    {
        // Change the seed a little. Otherwise the boulders with mushrooms would always be ones that
        // have moss too, because both would use the same random numbers.
        int mushroomSeed = HashCodeFor(chunkSeed, 7);
        List<int> spots = new List<int>();
        foreach (List<int> boulder in FindBoulders(rockColumns))
        {
            int boulderSeed = HashCodeFor(mushroomSeed, boulder[0]);
            bool hasMushrooms = Shares.IsChosen(boulderSeed, OneBoulderWithMushroomsIn, share);
            if (hasMushrooms && !TouchesChunkBorder(boulder))
            {
                List<int> openColumns = FindColumnsBeside(boulder);
                int choice = HashCodeFor(boulderSeed, 1) % openColumns.Count;
                spots.Add(openColumns[choice]);
            }
        }

        return spots;
    }

    /// <summary>Lists the columns directly around a boulder that does not touch the chunk border.</summary>
    private static List<int> FindColumnsBeside(List<int> boulder)
    {
        SortedSet<int> columns = new SortedSet<int>();
        foreach (int column in boulder)
        {
            // One step to each side, and one row up or down.
            columns.Add(column - 1);
            columns.Add(column + 1);
            columns.Add(column - ChunkSize);
            columns.Add(column + ChunkSize);
        }

        columns.ExceptWith(boulder);
        return new List<int>(columns);
    }

    /// <summary>Puts rock columns that touch each other into one group. Each group is one boulder.</summary>
    private static List<List<int>> FindBoulders(IEnumerable<int> rockColumns)
    {
        SortedSet<int> openColumns = new SortedSet<int>(rockColumns);
        List<List<int>> boulders = new List<List<int>>();
        while (openColumns.Count > 0)
        {
            int firstColumn = openColumns.Min;
            openColumns.Remove(firstColumn);
            List<int> boulder = new List<int> { firstColumn };

            // The list grows while the loop goes through it, until no more neighbours are found.
            for (int index = 0; index < boulder.Count; index++)
            {
                int x = boulder[index] % ChunkSize;
                int z = boulder[index] / ChunkSize;
                for (int neighbourX = Math.Max(0, x - 1); neighbourX <= Math.Min(ChunkSize - 1, x + 1); neighbourX++)
                {
                    for (int neighbourZ = Math.Max(0, z - 1); neighbourZ <= Math.Min(ChunkSize - 1, z + 1); neighbourZ++)
                    {
                        int neighbour = neighbourZ * ChunkSize + neighbourX;
                        if (openColumns.Remove(neighbour))
                        {
                            boulder.Add(neighbour);
                        }
                    }
                }
            }

            boulders.Add(boulder);
        }

        return boulders;
    }

    /// <summary>
    /// Boulders always lie completely inside one chunk. Rock at the border is part of a rock wall.
    /// Its other half could be decided differently, and the moss would end in a straight line.
    /// </summary>
    private static bool TouchesChunkBorder(List<int> boulder)
    {
        foreach (int column in boulder)
        {
            int x = column % ChunkSize;
            int z = column / ChunkSize;
            if (x == 0 || z == 0 || x == ChunkSize - 1 || z == ChunkSize - 1)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddMossAround(List<int> boulder, float[] strengths)
    {
        foreach (int column in boulder)
        {
            int rockX = column % ChunkSize;
            int rockZ = column / ChunkSize;
            for (int x = Math.Max(0, rockX - MossReach); x <= Math.Min(ChunkSize - 1, rockX + MossReach); x++)
            {
                for (int z = Math.Max(0, rockZ - MossReach); z <= Math.Min(ChunkSize - 1, rockZ + MossReach); z++)
                {
                    // 1 directly beside the rock, and less with every block further away.
                    double distance = Math.Sqrt((x - rockX) * (x - rockX) + (z - rockZ) * (z - rockZ));
                    float strength = (float)Math.Clamp(1.0 - (distance - 1.0) / (MossReach - 1.0), 0.0, 1.0);
                    int index = z * ChunkSize + x;
                    strengths[index] = Math.Max(strengths[index], strength);
                }
            }
        }
    }

    /// <summary>
    /// Mixes two numbers into one that looks random and is never negative. C#'s own
    /// HashCode does not work here, because it gives different results each time the game starts.
    /// </summary>
    private static int HashCodeFor(int firstNumber, int secondNumber)
    {
        // "unchecked" allows the numbers to get too large and start again from the other end.
        unchecked
        {
            uint hash = (uint)firstNumber * 374761393u + (uint)secondNumber * 668265263u;
            hash = (hash ^ (hash >> 13)) * 1274126177u;
            hash ^= hash >> 16;
            return (int)(hash & 0x7FFFFFFF);
        }
    }
}
