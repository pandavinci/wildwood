using System;

namespace Wildwood;

/// <summary>Which shapes the standing stones of an area have, see StoneOutlines. The order must stay: the world
/// seed chooses the number.</summary>
public enum StoneStyle
{
    Humped,
    Pointed,
    Flat,
    Waisted,
    Pillars,
}

/// <summary>
/// Decides which style belongs where. The world is divided into areas with uneven borders, about
/// 4000 blocks across. All standing stones of an area, small and colossal, have the same style.
/// This only depends on the seed and the position, so every chunk gets the same answer.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class StoneStyles
{
    // Each square of this size has one centre, and each place belongs to its nearest centre.
    private const int AreaSize = 4000;

    // The borders are bent by up to this many blocks. One bend is about so many blocks long.
    private const int BorderBend = 450;
    private const int BendLength = 1000;

    // See MonolithSites.GetRandomNumber.
    private const int CentreQuestion = 800;
    private const int StyleQuestion = 802;
    private const int BendQuestion = 803;

    /// <summary>The style of a place, in blocks.</summary>
    public static StoneStyle GetStyle(long worldSeed, int x, int z)
    {
        double bentX = x + BorderBend * (2 * GetNoise(worldSeed, x, z, BendQuestion) - 1);
        double bentZ = z + BorderBend * (2 * GetNoise(worldSeed, x, z, BendQuestion + 1) - 1);
        int squareX = (int)Math.Floor(bentX / AreaSize);
        int squareZ = (int)Math.Floor(bentZ / AreaSize);
        double shortestDistance = double.MaxValue;
        StoneStyle nearest = StoneStyle.Pointed;
        for (int areaX = squareX - 1; areaX <= squareX + 1; areaX++)
        {
            for (int areaZ = squareZ - 1; areaZ <= squareZ + 1; areaZ++)
            {
                // The centre stays in the middle part of its square, so that no area is tiny.
                double centreX = (areaX + 0.2 + 0.6 * GetPart(worldSeed, areaX, areaZ, CentreQuestion)) * AreaSize;
                double centreZ = (areaZ + 0.2 + 0.6 * GetPart(worldSeed, areaX, areaZ, CentreQuestion + 1)) * AreaSize;
                double distance = (centreX - bentX) * (centreX - bentX) + (centreZ - bentZ) * (centreZ - bentZ);
                if (distance < shortestDistance)
                {
                    shortestDistance = distance;
                    nearest = (StoneStyle)(MonolithSites.GetRandomNumber(worldSeed, areaX, areaZ, StyleQuestion) % 5);
                }
            }
        }

        return nearest;
    }

    /// <summary>The style of the middle of a chunk. All stones ask for their chunk, so that the answer
    /// does not depend on the spot they stand on in it.</summary>
    public static StoneStyle GetStyleOfChunk(long worldSeed, int chunkX, int chunkZ)
    {
        const int chunkSize = ColossalSites.ChunkSize;
        return GetStyle(worldSeed, chunkX * chunkSize + chunkSize / 2, chunkZ * chunkSize + chunkSize / 2);
    }

    /// <summary>A random number from 0 to 1.</summary>
    private static double GetPart(long worldSeed, int x, int z, int question)
    {
        return MonolithSites.GetRandomNumber(worldSeed, x, z, question) / (double)int.MaxValue;
    }

    /// <summary>Changes smoothly from 0 to 1 and back, with a new random value every BendLength blocks.</summary>
    private static double GetNoise(long worldSeed, int x, int z, int question)
    {
        int firstX = (int)Math.Floor((double)x / BendLength);
        int firstZ = (int)Math.Floor((double)z / BendLength);
        double partX = Smooth((double)x / BendLength - firstX);
        double partZ = Smooth((double)z / BendLength - firstZ);
        double north = GetPart(worldSeed, firstX, firstZ, question) * (1 - partX) + GetPart(worldSeed, firstX + 1, firstZ, question) * partX;
        double south = GetPart(worldSeed, firstX, firstZ + 1, question) * (1 - partX) + GetPart(worldSeed, firstX + 1, firstZ + 1, question) * partX;
        return north * (1 - partZ) + south * partZ;
    }

    private static double Smooth(double part)
    {
        return part * part * (3 - 2 * part);
    }
}
