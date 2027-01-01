namespace Wildwood;

/// <summary>
/// Decides which chunks look for a place for a magical pond. Each square of the world has one candidate, as
/// with the small monoliths, only the squares are smaller. This file only does the math, so that it can be
/// tested without the game.
/// </summary>
public static class MagicalPondSites
{
    // 11 chunks are 352 blocks. Only about 1 candidate in 7 has the right forest and level ground, so that the
    // real ponds are about 900 blocks apart. For small monoliths, a square is 1120 blocks wide.
    public const int SquareSize = 11;

    // The candidate lies in the first 3 chunks of its square, and the middle of a pond keeps 9 blocks away from the
    // edge of its chunk. So two ponds are at least 9 * 32 - 13 = 275 blocks apart.
    private const int ChoicesPerSquare = 3;

    // See MonolithSites.GetRandomNumber.
    private const int Question = 701;

    public static bool IsCandidate(long worldSeed, int chunkX, int chunkZ)
    {
        int squareX = chunkX / SquareSize;
        int squareZ = chunkZ / SquareSize;
        return chunkX % SquareSize == MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, Question) % ChoicesPerSquare
            && chunkZ % SquareSize == MonolithSites.GetRandomNumber(worldSeed, squareX, squareZ, Question + 1) % ChoicesPerSquare;
    }

    /// <summary>A starting number for the stones and the tree at this pond.</summary>
    public static int GetShapeSeed(long worldSeed, int chunkX, int chunkZ)
    {
        return MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, Question + 2);
    }
}
