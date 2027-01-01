using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Decides which chunk may get a colossal monolith. The world is divided into huge squares, and each
/// square has one candidate at most.
/// The game stores its forest and climate maps in "regions" of 16 x 16 chunks. While a chunk is
/// generated, only the maps of its own region are certainly there. So each square first chooses one
/// region, and then tries many chunks in it, in a fixed order. The first one in good forest wins.
/// All of this depends only on the seed, never on the order in which players discover the land.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class ColossalSites
{
    public const int ChunkSize = 32;

    // Size of a region: 16 chunks, or 512 blocks.
    public const int RegionSize = 16;

    // Normal play: a square is 20 x 20 regions, which are 10240 x 10240 blocks. Its region is one of
    // the first 16 in both directions, so two stones are always more than 1500 blocks apart.
    private const int RegionsPerSquare = 20;
    private const int RegionChoices = 16;

    // For testing: a square is 2 x 2 regions, which are 1024 x 1024 blocks. It always uses the first one.
    private const int RegionsPerSquareForTesting = 2;
    private const int RegionChoicesForTesting = 1;

    // So many chunks of the region are tried. They never lie at its edge. So the clearing around the
    // stone stays inside the region too.
    public const int Tries = 60;
    private const int FirstChoice = 1;
    private const int ChoicesPerRegion = RegionSize - 2;

    // Decides whether the place is used, see MonolithSites.GetRandomNumber.
    private const int ShareQuestion = 750;

    /// <summary>True if this region is the one that its square has chosen, and its place is used.</summary>
    /// <param name="share">The share of the places that are used. With 1, the answer is only about the choice.</param>
    public static bool IsChosenRegion(long worldSeed, int regionX, int regionZ, bool isTesting, double share = 1)
    {
        int regionsPerSquare = isTesting ? RegionsPerSquareForTesting : RegionsPerSquare;
        return GetChosenRegion(worldSeed, regionX / regionsPerSquare, regionZ / regionsPerSquare, isTesting) == (regionX, regionZ)
            && Shares.IsRegionUsed(worldSeed, regionX, regionZ, ShareQuestion, share);
    }

    private static (int RegionX, int RegionZ) GetChosenRegion(long worldSeed, int squareX, int squareZ, bool isTesting)
    {
        int regionsPerSquare = isTesting ? RegionsPerSquareForTesting : RegionsPerSquare;
        int choices = isTesting ? RegionChoicesForTesting : RegionChoices;
        int offsetX = MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, 11) % choices;
        int offsetZ = MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, 12) % choices;
        return (squareX * regionsPerSquare + offsetX, squareZ * regionsPerSquare + offsetZ);
    }

    /// <summary>
    /// Finds the candidate of a region: the first of its tries that lies in good forest.
    /// </summary>
    /// <param name="isGoodForest">Answers for a chunk whether the maps show good forest there.</param>
    /// <param name="firstQuestion">The giant stumps use other numbers here, so they get other places.</param>
    /// <returns>The chunk, or null if none of the tries fits.</returns>
    public static (int ChunkX, int ChunkZ)? FindCandidate(
        long worldSeed,
        int regionX,
        int regionZ,
        Func<int, int, bool> isGoodForest,
        int firstQuestion = 100)
    {
        for (int number = 0; number < Tries; number++)
        {
            // Two different question numbers for each try, and none of them is used elsewhere.
            int question = firstQuestion + 2 * number;
            int offsetX = FirstChoice + MonolithSites.GetRandomNumber(worldSeed, regionX, regionZ, question) % ChoicesPerRegion;
            int offsetZ = FirstChoice + MonolithSites.GetRandomNumber(worldSeed, regionX, regionZ, question + 1) % ChoicesPerRegion;
            int chunkX = regionX * RegionSize + offsetX;
            int chunkZ = regionZ * RegionSize + offsetZ;
            if (isGoodForest(chunkX, chunkZ))
            {
                return (chunkX, chunkZ);
            }
        }

        return null;
    }

    /// <summary>A starting number for the shape of the stone in this chunk.</summary>
    public static int GetShapeSeed(long worldSeed, int chunkX, int chunkZ)
    {
        return MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, 13);
    }

    /// <summary>Lists the chosen regions near a position whose place is used, the nearest first.</summary>
    public static List<(int RegionX, int RegionZ)> FindRegionsNear(long worldSeed, int x, int z, int distance, bool isTesting, double share = 1)
    {
        int regionsPerSquare = isTesting ? RegionsPerSquareForTesting : RegionsPerSquare;
        return FindRegionsNear(
            x,
            z,
            distance,
            regionsPerSquare,
            (squareX, squareZ) => GetChosenRegion(worldSeed, squareX, squareZ, isTesting),
            region => IsChosenRegion(worldSeed, region.RegionX, region.RegionZ, isTesting, share));
    }

    /// <summary>Lists the chosen regions near a position, for any size of the squares.</summary>
    /// <param name="getChosenRegion">Gives the chosen region of a square.</param>
    /// <param name="isUsed">The same question that the world generation asks about a region.</param>
    internal static List<(int RegionX, int RegionZ)> FindRegionsNear(
        int x,
        int z,
        int distance,
        int regionsPerSquare,
        Func<int, int, (int RegionX, int RegionZ)> getChosenRegion,
        Func<(int RegionX, int RegionZ), bool> isUsed)
    {
        const int regionInBlocks = RegionSize * ChunkSize;
        int squareInBlocks = regionsPerSquare * regionInBlocks;
        List<(int RegionX, int RegionZ)> regions = new List<(int RegionX, int RegionZ)>();

        // The distance from the position to the middle of a region.
        double GetDistance((int RegionX, int RegionZ) region)
        {
            double differenceX = (region.RegionX + 0.5) * regionInBlocks - x;
            double differenceZ = (region.RegionZ + 0.5) * regionInBlocks - z;
            return Math.Sqrt(differenceX * differenceX + differenceZ * differenceZ);
        }

        for (int squareX = Math.Max(0, x - distance) / squareInBlocks; squareX <= (x + distance) / squareInBlocks; squareX++)
        {
            for (int squareZ = Math.Max(0, z - distance) / squareInBlocks; squareZ <= (z + distance) / squareInBlocks; squareZ++)
            {
                (int RegionX, int RegionZ) region = getChosenRegion(squareX, squareZ);
                if (GetDistance(region) <= distance && isUsed(region))
                {
                    regions.Add(region);
                }
            }
        }

        regions.Sort((first, second) => GetDistance(first).CompareTo(GetDistance(second)));
        return regions;
    }
}
