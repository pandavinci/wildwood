using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>One part of a trunk that lies on the ground.</summary>
/// <param name="Along">Distance from the root plate to the start of this part.</param>
/// <param name="Across">How far this part is shifted sideways.</param>
/// <param name="Length">Length in blocks.</param>
public readonly record struct TrunkPiece(int Along, int Across, int Length);

/// <summary>A place next to a fallen log where its stump may stand.</summary>
/// <param name="Along">Position along the log. The log itself goes from 0 to its length - 1.</param>
/// <param name="Across">Position across the log. 0 is exactly in line with it.</param>
public readonly record struct StumpSpot(int Along, int Across);

/// <summary>
/// Where the parts of a fallen tree lie: the pieces of the trunk, the pit and the stump.
/// The shape of the roots is in RootPlate.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class UprootedTree
{
    // Free blocks between a log and its stump.
    private const int NearestStumpDistance = 2;
    private const int FarthestStumpDistance = 4;

    /// <summary>How many blocks the pit reaches out past the trunk on each side.</summary>
    public static int GetPitOverhang(int trunkThickness)
    {
        return trunkThickness > 1 ? 2 : 1;
    }

    /// <summary>
    /// Breaks a trunk in two. A short piece stays at the roots, then there is a gap, and the rest
    /// lies a little to the side. Together they are as long as the whole trunk was.
    /// </summary>
    public static List<TrunkPiece> BreakTrunk(int length, int trunkThickness, Func<float> nextRandom)
    {
        // Thin trunks keep 1 block at the roots, thick ones 2 or 3.
        int shortLength = trunkThickness > 1 && nextRandom() < 0.5f ? trunkThickness + 1 : trunkThickness;

        // The gap is 1 or 2 blocks, but the rest must stay at least 2 blocks long.
        bool hasRoomForWideGap = length - shortLength - 2 >= 2;
        int gap = hasRoomForWideGap && nextRandom() < 0.5f ? 2 : 1;
        int sidewaysShift = nextRandom() < 0.5f ? -1 : 1;

        int restStart = shortLength + gap;
        return new List<TrunkPiece>
        {
            new TrunkPiece(0, 0, shortLength),
            new TrunkPiece(restStart, sidewaysShift, length - restStart),
        };
    }

    /// <summary>
    /// Lists the places where the stump of a fallen log may stand, best ones first: near the
    /// start of the log and in line with it, then a little sideways, at the other end, and further away.
    /// </summary>
    public static List<StumpSpot> GetStumpSpots(int logLength, int stumpSize)
    {
        List<StumpSpot> spots = new List<StumpSpot>();
        int[] sidewaysShifts = { 0, -1, 1 };
        for (int distance = NearestStumpDistance; distance <= FarthestStumpDistance; distance++)
        {
            int alongBeforeStart = -distance - stumpSize;
            int alongAfterEnd = logLength + distance;
            foreach (int along in new[] { alongBeforeStart, alongAfterEnd })
            {
                foreach (int across in sidewaysShifts)
                {
                    spots.Add(new StumpSpot(along, across));
                }
            }
        }

        return spots;
    }

    /// <summary>
    /// True if a stump and its roots stay inside the chunk that is being generated and its direct
    /// neighbours. Call it once for x and once for z.
    /// </summary>
    /// <param name="positionInChunk">First block of the stump, counted from the start of its chunk.</param>
    public static bool IsStumpInReach(int positionInChunk, int stumpSize, int chunkSize)
    {
        // A thick root is one log and half a block further out, so 2 blocks on each side.
        const int rootLength = 2;
        int firstBlock = positionInChunk - rootLength;
        int lastBlock = positionInChunk + stumpSize - 1 + rootLength;
        return firstBlock >= -chunkSize && lastBlock < 2 * chunkSize;
    }
}
