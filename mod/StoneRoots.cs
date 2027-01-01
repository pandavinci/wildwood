using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Old roots around the foot of a colossal monolith. They lean against its base like buttresses, curve away
/// over the ground and dive into it. They never climb the stone, and they keep its entrance free.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class StoneRoots
{
    /// <summary>The roots end at this distance from the middle of the stone.</summary>
    public const int Reach = 20;

    /// <summary>No root is higher than this many blocks above the ground beside it.</summary>
    public const int LargestHeight = 3;

    // No root starts this close to the direction of the entrance, or crosses the way to it.
    private const double FreeAngle = 0.5;
    private const double FreeHalfWidth = 3;

    private const int BlocksBelow = 3;
    private const double StepLength = 0.2;

    /// <summary>Grows all roots of a stone.</summary>
    /// <param name="entranceAngle">Direction of the entrance: 0 is east, and a quarter circle is south.</param>
    /// <param name="getGround">Height of the highest ground block of a column.</param>
    /// <param name="isStone">True for the blocks of the stone.</param>
    public static List<ShapeBlock> Create(
        int middleX,
        int middleZ,
        double entranceAngle,
        Func<int, int, int> getGround,
        Func<int, int, int, bool> isStone,
        Func<float> nextRandom)
    {
        int lowest = int.MaxValue;
        int highest = 0;
        for (int column = 0; column < (2 * Reach + 1) * (2 * Reach + 1); column++)
        {
            int ground = getGround(middleX + column % (2 * Reach + 1) - Reach, middleZ + column / (2 * Reach + 1) - Reach);
            lowest = Math.Min(lowest, ground);
            highest = Math.Max(highest, ground);
        }

        int size = 2 * Reach + 1;
        Sculpture roots = new Sculpture(middleX - Reach, lowest - BlocksBelow, middleZ - Reach, size, highest - lowest + BlocksBelow + LargestHeight + 2, size);
        int count = 9 + (int)(nextRandom() * 2.99f);
        double share = (2 * Math.PI - 2 * FreeAngle) / count;
        for (int number = 0; number < count; number++)
        {
            double angle = entranceAngle + FreeAngle + (number + WoodShape.GetBetween(nextRandom, 0.2, 0.8)) * share;
            GrowRoot(roots, middleX, middleZ, angle,getGround, isStone, nextRandom);
        }

        roots.Cut((x, y, z) => y > getGround(x, z) + LargestHeight || IsWay(entranceAngle, x - middleX, z - middleZ));
        return roots.Finish((x, y, z) => y <= getGround(x, z) || isStone(x, y, z), WoodShape.WestEast);
    }

    /// <summary>True for the columns in front of the entrance.</summary>
    /// <param name="x">Counted from the middle of the stone.</param>
    public static bool IsWay(double entranceAngle, int x, int z)
    {
        double along = x * Math.Cos(entranceAngle) + z * Math.Sin(entranceAngle);
        double across = z * Math.Cos(entranceAngle) - x * Math.Sin(entranceAngle);
        return along > 0 && Math.Abs(across) < FreeHalfWidth;
    }

    private static void GrowRoot(
        Sculpture roots,
        int middleX,
        int middleZ,
        double angle,
        Func<int, int, int> getGround,
        Func<int, int, int, bool> isStone,
        Func<float> nextRandom)
    {
        double startX = middleX + 0.5;
        double startZ = middleZ + 0.5;
        int GetGround(double x, double z) => getGround((int)Math.Floor(x), (int)Math.Floor(z));

        // Go outwards from the far side, until the last block of stone at the height of the root is passed.
        double distance = ColossalMonolith.Reach + 2;
        bool IsStoneAt(double way)
        {
            double x = startX + way * Math.Cos(angle);
            double z = startZ + way * Math.Sin(angle);
            return isStone((int)Math.Floor(x), GetGround(x, z) + 2, (int)Math.Floor(z));
        }

        while (distance > 2 && !IsStoneAt(distance))
        {
            distance -= 0.25;
        }

        double strength = WoodShape.GetBetween(nextRandom, 0.5, 0.95);
        double length = Math.Min(Reach - 1.5 - distance, WoodShape.GetBetween(nextRandom, 5, 9));
        double rootX = startX + distance * Math.Cos(angle);
        double rootZ = startZ + distance * Math.Sin(angle);
        double side = nextRandom() < 0.5f ? -1 : 1;
        FillRoot(roots, rootX, rootZ, angle, side * WoodShape.GetBetween(nextRandom, 0.012, 0.035), length, strength, 2.5 * strength, getGround, nextRandom);

        // The stronger ones split.
        if (strength > 0.6)
        {
            double part = WoodShape.GetBetween(nextRandom, 0.2, 0.4) * length;
            FillRoot(
                roots,
                rootX + part * Math.Cos(angle),
                rootZ + part * Math.Sin(angle),
                angle - side * WoodShape.GetBetween(nextRandom, 0.4, 0.75),
                side * 0.02,
                0.7 * length,
                0.7 * strength,
                0.9 * strength,
                getGround,
                nextRandom);
        }
    }

    private static void FillRoot(
        Sculpture roots,
        double x,
        double z,
        double angle,
        double bend,
        double length,
        double strength,
        double startHeight,
        Func<int, int, int> getGround,
        Func<float> nextRandom)
    {
        double ground = getGround((int)Math.Floor(x), (int)Math.Floor(z));
        double phase = nextRandom() * 2 * Math.PI;
        for (double way = 0; way < length; way += StepLength)
        {
            double part = way / length;

            // Follow the ground slowly, so that the root bends over a step and does not break.
            ground += 0.2 * (getGround((int)Math.Floor(x), (int)Math.Floor(z)) - ground);
            double wave = 0.22 * Math.Sin(1.3 * way + phase) * Math.Min(1, 3 * part);
            double height = startHeight * Math.Exp(-3 * part) + wave + 0.35 * (1 - part) - 0.95 * Math.Pow(part, 4);
            double radius = Math.Max(0.4, strength * (0.8 - 0.45 * part));
            height = Math.Min(height, LargestHeight - radius - 0.5);

            // Filled down to the ground, so that it carries like a buttress.
            for (double up = height; up > -0.9; up -= radius)
            {
                roots.FillBall(x, ground + 1 + up, z, radius, WoodShape.GetLying(angle));
            }

            angle += bend + 0.05 * Math.Sin(0.9 * way + phase);
            x += StepLength * Math.Cos(angle);
            z += StepLength * Math.Sin(angle);
        }
    }
}
