using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Decides which chunk may get a giant stump. It works like ColossalSites, only with smaller squares:
/// each square of the world chooses one region, and the first chunk in good forest there wins.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class StumpSites
{
    // A square is 3 x 3 regions, which are 1536 x 1536 blocks. Its region is one of the first 2 in both
    // directions, so there is always at least one region between two stumps. About 6 in 7 places turn
    // out to be too wet or too steep, so the real stumps are much rarer than the squares.
    private const int RegionsPerSquare = 3;
    private const int RegionChoices = 2;

    // A region that belongs to a colossal monolith is never used. Then another one is drawn.
    private const int Draws = 20;

    // Decides whether the place is used, see MonolithSites.GetRandomNumber.
    private const int ShareQuestion = 751;

    /// <summary>True if this region is the one that its square has chosen, and its place is used.</summary>
    /// <param name="share">The share of the places that are used. With 1, the answer is only about the choice.</param>
    public static bool IsChosenRegion(long worldSeed, int regionX, int regionZ, bool isTesting, double share = 1)
    {
        return GetChosenRegion(worldSeed, regionX / RegionsPerSquare, regionZ / RegionsPerSquare, isTesting) == (regionX, regionZ)
            && Shares.IsRegionUsed(worldSeed, regionX, regionZ, ShareQuestion, share);
    }

    /// <param name="isTesting">True if the colossal monoliths are in their testing mode. Then they use
    /// other regions, and the stumps must avoid those.</param>
    private static (int RegionX, int RegionZ) GetChosenRegion(long worldSeed, int squareX, int squareZ, bool isTesting)
    {
        (int RegionX, int RegionZ) region = (0, 0);
        for (int draw = 0; draw < Draws; draw++)
        {
            int offsetX = MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, 500 + 2 * draw) % RegionChoices;
            int offsetZ = MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, 501 + 2 * draw) % RegionChoices;
            region = (squareX * RegionsPerSquare + offsetX, squareZ * RegionsPerSquare + offsetZ);
            if (!ColossalSites.IsChosenRegion(worldSeed, region.RegionX, region.RegionZ, isTesting))
            {
                break;
            }
        }

        return region;
    }

    /// <summary>Finds the candidate of a region, see ColossalSites.FindCandidate.</summary>
    public static (int ChunkX, int ChunkZ)? FindCandidate(long worldSeed, int regionX, int regionZ, Func<int, int, bool> isGoodForest)
    {
        return ColossalSites.FindCandidate(worldSeed, regionX, regionZ, isGoodForest, firstQuestion: 300);
    }

    /// <summary>A starting number for the shape of the stump in this chunk.</summary>
    public static int GetShapeSeed(long worldSeed, int chunkX, int chunkZ)
    {
        return MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, 14);
    }

    /// <summary>Lists the chosen regions near a position whose place is used, the nearest first.</summary>
    public static List<(int RegionX, int RegionZ)> FindRegionsNear(long worldSeed, int x, int z, int distance, bool isTesting, double share = 1)
    {
        return ColossalSites.FindRegionsNear(
            x,
            z,
            distance,
            RegionsPerSquare,
            (squareX, squareZ) => GetChosenRegion(worldSeed, squareX, squareZ, isTesting),
            region => IsChosenRegion(worldSeed, region.RegionX, region.RegionZ, isTesting, share));
    }
}
