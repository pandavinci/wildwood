using System;

namespace Wildwood;

/// <summary>How many trunks of both kinds stand in one chunk.</summary>
public readonly record struct TrunkCounts(int Conifers, int LeafyTrees);

/// <summary>
/// Tells dark conifer forests and light leafy forests apart. Conifers are trees with needles.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class ForestKind
{
    // The game stores the world in columns of 32 x 32 blocks, called chunks.
    private const int ChunkSize = 32;

    // Trees per chunk. Fewer are single trees in open land. Chosen by feeling, not measured.
    private const float FewestTreesOfForest = 4f;

    // Pine, larch, redwood and baldcypress are in the base game. The others may come from mods for
    // trees. A wood that is not in this list, and dead ("aged") wood, counts as leafy.
    private static readonly string[] ConiferWoods =
    {
        "pine", "larch", "redwood", "cypress", "spruce", "fir", "cedar", "yew", "hemlock", "juniper", "sequoia",
    };

    /// <summary>True if a kind of wood comes from a tree with needles.</summary>
    /// <param name="wood">Name of the wood in the game, for example "baldcypress".</param>
    public static bool IsConifer(string wood)
    {
        // Compare the end of the name, because there are names like "baldcypress" and "scotspine".
        return Array.Exists(ConiferWoods, conifer => wood.EndsWith(conifer, StringComparison.Ordinal));
    }

    /// <summary>
    /// The share of conifers around a column, from 0 (only leafy trees, or no trees) to 1. It changes
    /// smoothly from chunk to chunk, so the moss does not end in a straight line at their borders.
    /// </summary>
    /// <param name="nearbyCounts">The trunks of 3 x 3 chunks. The column is in the middle one.</param>
    /// <param name="localX">Position of the column in its chunk, from 0 to 31.</param>
    /// <param name="localZ">Position of the column in its chunk, from 0 to 31.</param>
    public static float GetConiferShare(TrunkCounts[,] nearbyCounts, int localX, int localZ)
    {
        float conifers = 0f;
        float allTrees = 0f;
        for (int chunkX = 0; chunkX < 3; chunkX++)
        {
            for (int chunkZ = 0; chunkZ < 3; chunkZ++)
            {
                // The weight is 1 in the middle of that chunk and 0 one chunk further away.
                float weightX = GetWeight(localX, chunkX - 1);
                float weightZ = GetWeight(localZ, chunkZ - 1);
                TrunkCounts counts = nearbyCounts[chunkX, chunkZ];
                conifers += weightX * weightZ * counts.Conifers;
                allTrees += weightX * weightZ * (counts.Conifers + counts.LeafyTrees);
            }
        }

        return allTrees > 0f ? conifers / allTrees : 0f;
    }

    /// <summary>
    /// True if enough trees really stand around a column. The forest map of the game can promise a forest where
    /// hardly any tree has grown. The parameters are the same as above.
    /// </summary>
    public static bool IsForest(TrunkCounts[,] nearbyCounts, int localX, int localZ)
    {
        float trees = 0f;
        for (int number = 0; number < 9; number++)
        {
            TrunkCounts counts = nearbyCounts[number % 3, number / 3];
            trees += GetWeight(localX, number % 3 - 1) * GetWeight(localZ, number / 3 - 1) * (counts.Conifers + counts.LeafyTrees);
        }

        return trees >= FewestTreesOfForest;
    }

    private static float GetWeight(int localPosition, int chunkOffset)
    {
        float middleOfChunk = (chunkOffset + 0.5f) * ChunkSize;
        float distance = Math.Abs(localPosition + 0.5f - middleOfChunk);
        return Math.Max(0f, 1f - distance / ChunkSize);
    }
}
