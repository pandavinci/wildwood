using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>The size of a fallen hollow trunk. All lengths are in blocks.</summary>
/// <param name="Middle">Height of the middle of the trunk above the ground.</param>
/// <param name="WayHalfWidth">Half the width of the way through it. It is free up to a height of 1.9 at least.</param>
/// <param name="Reach">No part is further away from the middle of the trunk than this.</param>
public sealed record TrunkSize(
    string Name,
    double ShortestLength,
    double LongestLength,
    double OuterRadius,
    double InnerRadius,
    double Middle,
    double WayHalfWidth,
    double SteepestSlope,
    int Reach)
{
    public static readonly TrunkSize Medium = new TrunkSize("medium hollow trunk", 10, 16, 1.72, 1.32, 1.15, 0.75, 0.1, 11);
    public static readonly TrunkSize Giant = new TrunkSize("GIANT hollow trunk", 25, 38, 4.1, 2.95, 2.75, 1.8, 0.12, 25);

    /// <summary>The number of a size is saved with the world.</summary>
    public static readonly TrunkSize[] All = { Medium, Giant };
}

/// <summary>
/// The trunk of a tree that fell long ago. It rotted from the inside, so only a shell with cracks and holes is
/// left, partly sunk into the ground, with broken ends that are both open. This file only does the math, so that
/// it can be tested without the game.
/// </summary>
/// <param name="Wood">The materials are those of WoodShape.</param>
/// <param name="Floors">The height of the ground for all columns of the way through the trunk.</param>
/// <param name="Ground">The height of the straight line below the trunk, at its middle.</param>
public sealed record HollowTrunk(TrunkSize Size, double X, double Z, double Angle, double Length, List<ShapeBlock> Wood, Dictionary<(int X, int Z), int> Floors, double Ground, double Slope)
{
    // The ground may be this much higher or lower than a straight line along the trunk.
    private const double LargestBump = 1.3;

    // The way goes on for this many blocks before both ends.
    private const double WayBeforeEnds = 1.5;
    private const int BlocksBelow = 4;

    /// <summary>A narrow split along the trunk, or a rotten hole in it.</summary>
    /// <param name="Along">Its middle, counted from the middle of the trunk.</param>
    /// <param name="Around">Its direction around the trunk. A quarter circle is straight up.</param>
    private readonly record struct Gap(double Along, double Around, double HalfLength, double HalfWidth);

    /// <summary>Looks for level ground, and lays a trunk on it.</summary>
    /// <param name="x">The middle of the trunk in the world. Block 7 goes from 7 to 8.</param>
    /// <param name="angle">The direction from its foot to its top: 0 is east, and a quarter circle is south.</param>
    /// <param name="getGround">Height of the highest ground block, or null where nothing may be built.</param>
    /// <returns>Null if the ground does not fit.</returns>
    public static HollowTrunk? TryPlan(TrunkSize size, double x, double z, double angle, double length, Func<int, int, int?> getGround, Func<float> nextRandom)
    {
        if (FindLine(size, x, z, angle, length, getGround) is not { } line)
        {
            return null;
        }

        double cosine = Math.Cos(angle);
        double sine = Math.Sin(angle);
        double half = length / 2;
        (double meanGround, double slope) = line;
        double GetLine(double along) => meanGround + slope * along;
        Dictionary<(int X, int Z), int> floors = new Dictionary<(int X, int Z), int>();
        double halfColumn = (Math.Abs(cosine) + Math.Abs(sine)) / 2;
        int reach = size.Reach;
        int middleX = (int)Math.Floor(x);
        int middleZ = (int)Math.Floor(z);
        for (int column = 0; column < (2 * reach + 1) * (2 * reach + 1); column++)
        {
            int blockX = middleX + column % (2 * reach + 1) - reach;
            int blockZ = middleZ + column / (2 * reach + 1) - reach;
            double along = (blockX + 0.5 - x) * cosine + (blockZ + 0.5 - z) * sine;
            double across = (blockZ + 0.5 - z) * cosine - (blockX + 0.5 - x) * sine;
            if (Math.Abs(along) <= half + WayBeforeEnds && Math.Abs(across) < size.WayHalfWidth + halfColumn)
            {
                floors[(blockX, blockZ)] = (int)Math.Floor(GetLine(along) + 0.25);
            }
        }

        HollowTrunk trunk = new HollowTrunk(size, x, z, angle, length, new List<ShapeBlock>(), floors, meanGround, slope);
        HollowTrunkFloor.DigDips(floors, trunk, nextRandom);
        int GetGround(int blockX, int blockZ) => floors.TryGetValue((blockX, blockZ), out int floor)
            ? floor
            : getGround(blockX, blockZ) ?? (int)Math.Floor(meanGround);
        int lowest = (int)Math.Floor(meanGround - Math.Abs(slope) * half) - BlocksBelow;
        int height = (int)Math.Ceiling(2 * Math.Abs(slope) * half + 2 * size.OuterRadius) + BlocksBelow + 4;
        Sculpture wood = new Sculpture(middleX - reach, lowest, middleZ - reach, 2 * reach + 1, height, 2 * reach + 1);
        FillShell(wood, size, x, z, angle, length, GetLine, nextRandom);
        wood.FillDown((cellX, cellZ) => GetLine((cellX - x) * cosine + (cellZ - z) * sine) + 2);
        CutWay(wood, size, x, z, angle, GetLine);
        HollowTrunkFloor.Add(wood, trunk, lowest, GetLine, GetGround, nextRandom);
        List<ShapeBlock> blocks = wood.Finish((blockX, y, blockZ) => y <= GetGround(blockX, blockZ), WoodShape.Bare);
        return trunk with { Wood = blocks };
    }

    /// <summary>The place of a point in the world, counted along and across the trunk from its middle.</summary>
    public (double Along, double Across) GetPlace(double worldX, double worldZ)
    {
        return (
            (worldX - X) * Math.Cos(Angle) + (worldZ - Z) * Math.Sin(Angle),
            (worldZ - Z) * Math.Cos(Angle) - (worldX - X) * Math.Sin(Angle));
    }

    /// <summary>True for a column between the ends of the trunk.</summary>
    public bool IsInside(int x, int z)
    {
        (double along, double across) = GetPlace(x + 0.5, z + 0.5);
        return Math.Abs(along) < Length / 2 - 0.5 && Math.Abs(across) < Size.InnerRadius;
    }

    /// <summary>All columns inside of the trunk with a roof of wood above them.</summary>
    public HashSet<(int X, int Z)> FindDarkColumns()
    {
        HashSet<(int X, int Z)> columns = new HashSet<(int X, int Z)>();
        foreach (ShapeBlock block in Wood)
        {
            if (IsInside(block.X, block.Z) && IsRoof(block))
            {
                columns.Add((block.X, block.Z));
            }
        }

        return columns;
    }

    /// <summary>True for the floor and the inner walls below a closed roof.</summary>
    public bool IsBelowRoof(ShapeBlock block, HashSet<(int X, int Z)> darkColumns)
    {
        return darkColumns.Contains((block.X, block.Z)) && !IsRoof(block);
    }

    private bool IsRoof(ShapeBlock block)
    {
        (double along, _) = GetPlace(block.X + 0.5, block.Z + 0.5);
        return block.Y > Ground + Slope * along + Size.Middle + 0.6;
    }

    /// <summary>True if the ground is level enough. This is much faster than TryPlan.</summary>
    public static bool Fits(TrunkSize size, double x, double z, double angle, double length, Func<int, int, int?> getGround)
    {
        return FindLine(size, x, z, angle, length, getGround) != null;
    }

    /// <summary>The height of the ground at the middle of the trunk, and its slope along the trunk. Null if it does not fit.</summary>
    private static (double MeanGround, double Slope)? FindLine(TrunkSize size, double x, double z, double angle, double length, Func<int, int, int?> getGround)
    {
        double cosine = Math.Cos(angle);
        double sine = Math.Sin(angle);
        double half = length / 2;
        List<(double Along, int Ground)> grounds = new List<(double Along, int Ground)>();
        for (double along = -half - WayBeforeEnds; along <= half + WayBeforeEnds; along += 0.5)
        {
            for (int side = -1; side <= 1; side++)
            {
                double across = side * size.OuterRadius * 0.75;
                if (getGround((int)Math.Floor(x + along * cosine - across * sine), (int)Math.Floor(z + along * sine + across * cosine)) is not { } ground)
                {
                    return null;
                }

                grounds.Add((along, ground));
            }
        }

        // The straight line that fits the ground best ("least squares").
        double meanAlong = 0;
        double meanGround = 0;
        foreach ((double along, int ground) in grounds)
        {
            meanAlong += along / grounds.Count;
            meanGround += (double)ground / grounds.Count;
        }

        double products = 0;
        double squares = 0;
        foreach ((double along, int ground) in grounds)
        {
            products += (along - meanAlong) * (ground - meanGround);
            squares += (along - meanAlong) * (along - meanAlong);
        }

        // From here on, the height at the middle of the trunk counts.
        double slope = products / squares;
        meanGround -= slope * meanAlong;
        bool fits = Math.Abs(slope) <= size.SteepestSlope
            && grounds.TrueForAll(place => Math.Abs(place.Ground - meanGround - slope * place.Along) <= LargestBump);
        return fits ? (meanGround, slope) : null;
    }

    private static void FillShell(
        Sculpture wood,
        TrunkSize size,
        double x,
        double z,
        double angle,
        double length,
        Func<double, double> getLine,
        Func<float> nextRandom)
    {
        double Between(double smallest, double largest) => WoodShape.GetBetween(nextRandom, smallest, largest);
        double half = length / 2;
        double[] phases = new double[10];
        for (int number = 0; number < phases.Length; number++)
        {
            phases[number] = nextRandom() * 2 * Math.PI;
        }

        // Splinters at both ends. Between two of them, the edge goes in or out in a straight line.
        double[,] splinters = new double[2, 18];
        for (int number = 0; number < splinters.Length; number++)
        {
            splinters[number % 2, number / 2] = nextRandom();
        }

        double scale = size.OuterRadius / 4;
        List<Gap> gaps = new List<Gap>();
        for (int number = 0; number < 3 + (int)(length / 9); number++)
        {
            // Long, narrow cracks. They start above the ground, or the trunk would fall apart.
            gaps.Add(new Gap(Between(-half, half), Between(0.6, Math.PI - 0.6), Between(2, 0.22 * length), Between(0.25, 0.45)));
        }

        for (int number = 0; number < 2 + (int)(length / 12); number++)
        {
            double holeSize = Between(0.7, 1.7) * Math.Max(0.55, scale);
            gaps.Add(new Gap(Between(-0.8 * half, 0.8 * half), Between(0.45, Math.PI - 0.45), holeSize, 0.75 * holeSize));
        }

        byte lying = WoodShape.GetLying(angle);
        double endLength = Math.Max(1.2, 3.2 * scale);
        for (int cellX = 0; cellX < wood.Grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < wood.Grid.SizeZ; cellZ++)
            {
                (double worldX, _, double worldZ) = wood.GetPosition(cellX, 0, cellZ);
                double along = (worldX - x) * Math.Cos(angle) + (worldZ - z) * Math.Sin(angle);
                double across = (worldZ - z) * Math.Cos(angle) - (worldX - x) * Math.Sin(angle);
                if (Math.Abs(along) > half || Math.Abs(across) > 1.7 * size.OuterRadius)
                {
                    continue;
                }

                for (int cellUp = 0; cellUp < wood.Grid.SizeUp; cellUp++)
                {
                    double up = wood.GetPosition(0, cellUp, 0).Y - getLine(along) - 1 - size.Middle;
                    double around = Math.Atan2(up, across);
                    double distance = Math.Sqrt(up * up + across * across);
                    if (distance > 1.7 * size.OuterRadius)
                    {
                        continue;
                    }

                    // The foot is thicker, with the stumps of its roots. Furrows run along the bark.
                    double fromFoot = along + half;
                    double turned = around + 0.02 * along;
                    double flare = Math.Exp(-fromFoot / (3.5 * scale + 0.5));
                    double outer = size.OuterRadius * (1.03 - 0.12 * fromFoot / length + 0.24 * flare * (1 + 0.8 * Math.Cos(5 * turned + phases[0])))
                        + 0.05 * size.OuterRadius * Math.Cos(2 * turned + phases[1] + 0.12 * along)
                        + 0.13 * Math.Sqrt(scale) * Math.Cos(15 * turned + phases[2] + 0.5 * Math.Sin(0.4 * along))
                        + 0.1 * Math.Sqrt(scale) * Math.Cos(26 * turned + phases[3]);
                    double inner = size.InnerRadius
                        + 0.09 * size.InnerRadius * (Math.Cos(3 * around + phases[4] + 0.3 * along) - 1) * Math.Min(1, scale)
                        + 0.1 * scale * Math.Cos(7 * around + phases[5] - 0.5 * along);

                    // The upper side breaks off first, so the ends slant back.
                    double place = (around / (2 * Math.PI) + 0.5) * splinters.GetLength(1);
                    int end = along < 0 ? 0 : 1;
                    int first = (int)place % splinters.GetLength(1);
                    double share = place - Math.Floor(place);
                    double splinter = splinters[end, first] * (1 - share) + splinters[end, (first + 1) % splinters.GetLength(1)] * share;
                    double missing = endLength * (0.75 * splinter + 0.35 * Math.Max(0, up / size.OuterRadius));
                    bool isBroken = half - Math.Abs(along) < missing;
                    if (distance > outer || distance < inner || isBroken || IsInGap(gaps, along, around, size.OuterRadius))
                    {
                        continue;
                    }

                    // The bark has fallen off in large patches. Below it, the wood is grey.
                    double bark = Math.Sin(0.55 * along / Math.Max(0.5, scale) + phases[6]) + Math.Sin(3 * around + phases[7]) + 0.7 * Math.Sin(0.9 * along + 2 * around + phases[8]);
                    byte material = distance < inner + 0.35 ? (up < 0 ? WoodShape.Rotten : WoodShape.Inside) : bark > -0.35 ? lying : WoodShape.Bare;
                    wood.Grid.Set(cellX, cellUp, cellZ, material);
                }
            }
        }

        // What is left of some branches, on the upper half.
        for (int number = 0; number < 2 + (int)(length / 14); number++)
        {
            double along = Between(-0.3 * half, 0.8 * half);
            double around = number % 2 == 0 ? Between(0.15, 0.9) : Math.PI - Between(0.15, 0.9);
            double branchRadius = Between(0.24, 0.34) * Math.Max(1.4, size.OuterRadius) * 0.75;
            for (double way = 0.9 * size.OuterRadius; way < size.OuterRadius + Between(0.7, 1.7) * Math.Max(0.6, scale); way += 0.2)
            {
                double alongHere = along + 0.5 * (way - 0.9 * size.OuterRadius);
                double across = way * Math.Cos(around);
                wood.FillBall(
                    x + alongHere * Math.Cos(angle) - across * Math.Sin(angle),
                    getLine(along) + 1 + size.Middle + way * Math.Sin(around),
                    z + alongHere * Math.Sin(angle) + across * Math.Cos(angle),
                    branchRadius,
                    WoodShape.Bare);
            }
        }
    }

    private static bool IsInGap(List<Gap> gaps, double along, double around, double radius)
    {
        foreach (Gap gap in gaps)
        {
            double side = WoodShape.GetAngleBetween(around, gap.Around + 0.04 * Math.Sin(2 * along)) * radius / gap.HalfWidth;
            double length = (along - gap.Along) / gap.HalfLength;
            if (side * side + length * length < 1)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The lowest part of the inside is rotted away. HollowTrunkFloor lays the floor there.</summary>
    private static void CutWay(Sculpture wood, TrunkSize size, double x, double z, double angle, Func<double, double> getLine)
    {
        for (int cellX = 0; cellX < wood.Grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < wood.Grid.SizeZ; cellZ++)
            {
                (double worldX, _, double worldZ) = wood.GetPosition(cellX, 0, cellZ);
                double along = (worldX - x) * Math.Cos(angle) + (worldZ - z) * Math.Sin(angle);
                double across = (worldZ - z) * Math.Cos(angle) - (worldX - x) * Math.Sin(angle);
                for (int cellUp = 0; cellUp < wood.Grid.SizeUp && Math.Abs(across) < size.InnerRadius; cellUp++)
                {
                    double up = wood.GetPosition(0, cellUp, 0).Y - getLine(along) - 1;
                    double roof = size.Middle + Math.Sqrt(size.InnerRadius * size.InnerRadius - across * across);
                    bool isWay = Math.Abs(across) < size.WayHalfWidth && up < Math.Min(roof, size.Middle);

                    // As wide as the cells that a player touches, who can also turn on the way.
                    bool isBelowRoof = Math.Abs(across) < 0.65 && up < size.Middle + size.InnerRadius;
                    if (isWay || isBelowRoof)
                    {
                        wood.Grid.Set(cellX, cellUp, cellZ, CellGrid.Empty);
                    }
                }
            }
        }
    }
}
