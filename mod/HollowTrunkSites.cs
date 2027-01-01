using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Decides which chunks look for a place for a fallen hollow trunk. The medium ones are drawn chunk by chunk, and
/// the giant ones as with StumpSites. This file only does the math, so that it can be tested without the game.
/// </summary>
public static class HollowTrunkSites
{
    // About one per 400 x 400 blocks of forest is wanted, which are 156 chunks. About half of the chunks find
    // no level place.
    private const int OneInChunks = 80;

    // Among the giant stumps, one in this many has its trunk lying beside it.
    private const int OneStumpInWithTrunk = 3;

    // See MonolithSites.GetRandomNumber.
    private const int MediumQuestion = 720;
    private const int SeedQuestion = 721;
    private const int StumpQuestion = 722;
    private const int RegionQuestion = 730;
    private const int ShareQuestion = 752;
    private const int TryQuestion = 900;

    // The stumps always use one of the first two rows of regions in a square of 3 x 3. So the third one is free.
    private const int RegionsPerSquare = 3;
    private const int Row = 2;

    public static bool IsMediumCandidate(long worldSeed, int chunkX, int chunkZ)
    {
        return MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, MediumQuestion) % OneInChunks == 0;
    }

    /// <summary>True if the giant stump of this chunk may have its trunk beside it. The stump itself must exist too.</summary>
    /// <param name="share">The share of the places for giant trunks that are used.</param>
    public static bool HasStumpWithTrunk(long worldSeed, int chunkX, int chunkZ, double share)
    {
        return Shares.IsChosen(MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, StumpQuestion), OneStumpInWithTrunk, share / OneStumpInWithTrunk);
    }

    /// <summary>A starting number for the place and the shape of the trunk of this chunk.</summary>
    public static int GetSeed(long worldSeed, int chunkX, int chunkZ)
    {
        return MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, SeedQuestion);
    }

    /// <summary>True if this region is the one that its square has chosen for a giant trunk, and its place is used.</summary>
    /// <param name="isTesting">True if the colossal monoliths are in their testing mode, see StumpSites.</param>
    /// <param name="share">The share of the places that are used. With 1, the answer is only about the choice.</param>
    public static bool IsChosenRegion(long worldSeed, int regionX, int regionZ, bool isTesting, double share = 1)
    {
        return GetChosenRegion(worldSeed, regionX / RegionsPerSquare, regionZ / RegionsPerSquare, isTesting) == (regionX, regionZ)
            && Shares.IsRegionUsed(worldSeed, regionX, regionZ, ShareQuestion, share);
    }

    private static (int RegionX, int RegionZ) GetChosenRegion(long worldSeed, int squareX, int squareZ, bool isTesting)
    {
        int first = MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, RegionQuestion) % RegionsPerSquare;
        for (int number = 0; number < RegionsPerSquare; number++)
        {
            (int RegionX, int RegionZ) region = (squareX * RegionsPerSquare + Row, squareZ * RegionsPerSquare + (first + number) % RegionsPerSquare);
            if (!ColossalSites.IsChosenRegion(worldSeed, region.RegionX, region.RegionZ, isTesting))
            {
                return region;
            }
        }

        // Not reached: two chosen regions of the colossal monoliths are never side by side.
        return (squareX * RegionsPerSquare + Row, squareZ * RegionsPerSquare + first);
    }

    /// <summary>Finds the candidate of a region, see ColossalSites.FindCandidate.</summary>
    public static (int ChunkX, int ChunkZ)? FindCandidate(long worldSeed, int regionX, int regionZ, Func<int, int, bool> isGoodForest)
    {
        return ColossalSites.FindCandidate(worldSeed, regionX, regionZ, isGoodForest, firstQuestion: TryQuestion);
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
