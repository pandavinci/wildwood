using System;

namespace Wildwood;

/// <summary>
/// The shape of one big rock wall. It only does maths and knows nothing about the game.
/// A wall is longer than a chunk, so several chunks build it together. Each chunk asks this class
/// for the height of its own columns. The answer depends only on the position, never on the chunk
/// that asks, so the parts always fit together.
/// </summary>
/// <param name="CenterX">Middle of the wall.</param>
/// <param name="CenterZ">Middle of the wall.</param>
/// <param name="Angle">Direction of the wall in radians.</param>
/// <param name="HalfLength">Half of its length in blocks.</param>
/// <param name="HalfThickness">Half of its thickness in blocks, without the ledges.</param>
/// <param name="Height">Height of its highest part in blocks.</param>
public readonly record struct RockFormation(int CenterX, int CenterZ, double Angle, double HalfLength, double HalfThickness, double Height)
{
    // Ledges stick out this many blocks on both sides of the wall.
    public const double LedgeWidth = 2.0;

    // The wall is slightly bent. Its middle line moves this many blocks to the side.
    public const double Bend = 2.0;

    // Heights are rounded to steps of 2 blocks, which makes flat ledges on top.
    private const int StepHeight = 2;

    /// <summary>Height of the rock above the ground at a position. 0 means there is no rock.</summary>
    /// <param name="noise">Smooth random values from 0 to 1 for each position.</param>
    public int GetHeight(int x, int z, Func<double, double, double> noise)
    {
        // Turn the position, to measure along and across the wall.
        double offsetX = x - CenterX;
        double offsetZ = z - CenterZ;
        double cosine = Math.Cos(Angle);
        double sine = Math.Sin(Angle);
        double along = offsetX * cosine + offsetZ * sine;
        double across = offsetZ * cosine - offsetX * sine;

        // 0 is the middle of the wall, 1 is one of its two ends.
        double partOfLength = Math.Abs(along) / HalfLength;
        if (partOfLength >= 1.0)
        {
            return 0;
        }

        // Bend the wall like a flat letter S.
        across += Math.Sin(along / HalfLength * Math.PI) * Bend;
        double distanceToMiddleLine = Math.Abs(across);
        if (distanceToMiddleLine > HalfThickness + LedgeWidth)
        {
            return 0;
        }

        // The wall gets lower towards its ends, and its top edge goes up and down.
        double taper = 1.0 - partOfLength * partOfLength * partOfLength;
        double unevenness = 0.6 + 0.4 * noise(x, z);
        double crestHeight = Height * taper * unevenness;

        // Outside of the wall itself there are ledges at different heights, and gaps between them.
        // The numbers added to the position give the ledges their own noise pattern.
        if (distanceToMiddleLine > HalfThickness)
        {
            double ledgeNoise = noise(x + 5000.0, z + 5000.0);
            if (ledgeNoise < 0.4)
            {
                return 0;
            }

            double partOfHeight = ledgeNoise < 0.55 ? 0.3 : 0.6;
            crestHeight *= partOfHeight;
        }

        int steps = (int)Math.Round(crestHeight / StepHeight);
        return steps * StepHeight;
    }
}
