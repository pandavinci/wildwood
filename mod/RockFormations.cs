using System;
using System.Collections.Generic;
using System.Linq;

namespace Wildwood;

/// <summary>
/// The shapes of the large natural stones at magical ponds, see PondFormation. All of them are made of a few
/// worn boulders that grow into each other. This file only does the math, so that it can be tested without
/// the game.
/// </summary>
public static class RockFormations
{
    /// <summary>All stones end at this distance from the middle of the pond.</summary>
    public const int Reach = 13;

    private const int Attempts = 16;
    private const int FewestRingStones = 6;

    // The stones on the bank stand on ground with at most this difference to the water.
    private const int LargestStep = 2;

    /// <summary>One worn boulder: its middle, half of its length, height and width, and how it is turned.</summary>
    /// <param name="Squareness">2 is a ball, and larger numbers come closer to a box.</param>
    private readonly record struct Lump(
        double X, double Y, double Z, double HalfLength, double HalfHeight, double HalfWidth, double Turn, double Tilt = 0, double Squareness = 2.8);

    /// <summary>Everything that the shapes need to know about the pond.</summary>
    private sealed record Site(
        PondShape Pond, double X, double Z, Func<int, int, WaterColumn?> GetColumn, HashSet<(int X, int Y, int Z)> Taken, Func<float> NextRandom)
    {
        /// <summary>The height of the water, as a height between blocks.</summary>
        public double Surface => Pond.Water + 1;

        public double Between(double smallest, double largest) => WoodShape.GetBetween(NextRandom, smallest, largest);

        /// <summary>The distance from the middle to the bank.</summary>
        public double GetEdge(double angle)
        {
            double distance = 0;
            while (Pond.Bottoms.ContainsKey(GetBlock(GetPlace(angle, distance))))
            {
                distance += 0.25;
            }

            return distance;
        }

        public (double X, double Z) GetPlace(double angle, double distance) => (X + distance * Math.Cos(angle), Z + distance * Math.Sin(angle));

        public static (int X, int Z) GetBlock((double X, double Z) place) => ((int)Math.Floor(place.X), (int)Math.Floor(place.Z));

        /// <summary>The top of the ground on the bank, or null if it is too steep there or not free.</summary>
        public double? GetFloor((double X, double Z) place)
        {
            (int x, int z) = GetBlock(place);
            return GetColumn(x, z) is { IsWet: false } column && Math.Abs(column.Ground - Pond.Water) <= LargestStep ? column.Ground + 1 : null;
        }
    }

    /// <summary>Plans the stones of a formation.</summary>
    /// <param name="taken">Blocks that something else already uses.</param>
    /// <returns>Separate stones, or an empty list if there is no room.</returns>
    public static List<List<ShapeBlock>> Plan(
        PondFormation formation,
        PondShape pond,
        Func<int, int, WaterColumn?> getColumn,
        HashSet<(int X, int Y, int Z)> taken,
        Func<float> nextRandom)
    {
        (int x, int z) = MagicalPlan.GetMiddle(pond);
        Site site = new Site(pond, x + 0.5, z + 0.5, getColumn, taken, nextRandom);
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            double angle = nextRandom() * 2 * Math.PI;
            if (formation == PondFormation.StoneRing)
            {
                List<List<ShapeBlock>> ring = PlanRing(site, angle);
                if (ring.Count >= FewestRingStones)
                {
                    return ring;
                }

                continue;
            }

            List<Lump>? lumps = formation switch
            {
                PondFormation.Arch => GetArch(site, angle),
                PondFormation.LeaningRock => GetLeaningRock(site, angle),
                PondFormation.BalancedStones => GetBalancedStones(site, angle),
                PondFormation.Island => GetIsland(site, angle),
                PondFormation.Overhang => GetOverhang(site, angle),
                _ => null,
            };
            List<ShapeBlock>? stone = lumps == null ? null : Build(site, lumps);
            if (stone != null)
            {
                return new List<List<ShapeBlock>> { stone };
            }
        }

        return new List<List<ShapeBlock>>();
    }

    /// <summary>Free places below a roof of rock, where glowworms can hang.</summary>
    public static List<(int X, int Y, int Z)> FindGlowSpots(List<ShapeBlock> stone, int water)
    {
        const int smallestCeiling = 160; // of 16 x 16 voxels
        HashSet<(int X, int Y, int Z)> blocks = new HashSet<(int X, int Y, int Z)>(stone.Select(block => (block.X, block.Y, block.Z)));
        return stone
            .Where(block => block.Y > water + 2 && !blocks.Contains((block.X, block.Y - 1, block.Z)))
            .Where(block => block.Boxes.Sum(box => box.Up1 == 0 ? (box.X2 - box.X1) * (box.Z2 - box.Z1) : 0) >= smallestCeiling)
            .Select(block => (block.X, block.Y - 1, block.Z))
            .ToList();
    }

    // ------------------------------------------------------------------ The formations

    /// <summary>Upright stones around the water, of different heights, with a gap to walk through.</summary>
    private static List<List<ShapeBlock>> PlanRing(Site site, double firstAngle)
    {
        const int places = 10;
        List<List<ShapeBlock>> ring = new List<List<ShapeBlock>>();
        HashSet<(int X, int Y, int Z)> taken = new HashSet<(int X, int Y, int Z)>(site.Taken);
        for (int number = 1; number < places; number++)
        {
            double angle = firstAngle + (number + site.Between(-0.16, 0.16)) * 2 * Math.PI / places;
            (double x, double z) = site.GetPlace(angle, site.GetEdge(angle) + site.Between(1.5, 2.2));
            if (site.GetFloor((x, z)) is not { } floor)
            {
                continue;
            }

            // Every third one is only a low stump of rock, and some of the others lean.
            double height = number % 3 == 0 ? site.Between(1.1, 1.7) : site.Between(2.4, 4.2);
            double halfLength = site.Between(0.75, 1.15);
            Lump lump = new Lump(
                x, floor + height / 2 - 0.6, z, halfLength, height / 2 + 0.6, halfLength * site.Between(0.65, 0.9), site.NextRandom() * Math.PI, site.Between(-0.22, 0.22));
            if (Build(site with { Taken = taken }, new List<Lump> { lump }) is { } stone)
            {
                ring.Add(stone);
                taken.UnionWith(stone.Select(block => (block.X, block.Y, block.Z)));
            }
        }

        return ring;
    }

    /// <summary>A thick arch from bank to bank over one side of the pond.</summary>
    private static List<Lump>? GetArch(Site site, double angle)
    {
        const int steps = 16;
        double secondAngle = angle + site.Between(2.1, 2.7);
        (double X, double Z) first = site.GetPlace(angle, site.GetEdge(angle) + 1.3);
        (double X, double Z) second = site.GetPlace(secondAngle, site.GetEdge(secondAngle) + 1.3);
        if (site.GetFloor(first) is not { } firstFloor || site.GetFloor(second) is not { } secondFloor)
        {
            return null;
        }

        double rise = site.Between(4.6, 5.8);
        double turn = Math.Atan2(second.Z - first.Z, second.X - first.X);
        double lopsided = site.Between(-0.12, 0.12);
        List<Lump> lumps = new List<Lump>();
        for (int step = 0; step <= steps; step++)
        {
            double part = (double)step / steps;

            // The highest point is not quite in the middle, and the feet are thicker than the top.
            double bow = Math.Pow(Math.Sin(Math.PI * Math.Clamp(part + lopsided * Math.Sin(Math.PI * part), 0, 1)), 0.75);
            double radius = (1.55 - 0.65 * bow) * site.Between(0.88, 1.14);
            lumps.Add(new Lump(
                first.X + part * (second.X - first.X),
                firstFloor + part * (secondFloor - firstFloor) + 0.1 + rise * bow,
                first.Z + part * (second.Z - first.Z),
                radius,
                radius * 0.9,
                radius * 1.05,
                turn));
        }

        return lumps;
    }

    /// <summary>A tall rock that rises from the middle of the water and leans to one side.</summary>
    private static List<Lump>? GetLeaningRock(Site site, double angle)
    {
        const int steps = 9;
        if (GetShallowFloor(site) is not { } floor)
        {
            return null;
        }

        double height = site.Between(8.5, 11);
        double lean = site.Between(2.4, 3.6);
        double turn = angle + site.Between(-0.4, 0.4);
        List<Lump> lumps = new List<Lump>();
        for (int step = 0; step <= steps; step++)
        {
            double part = (double)step / steps;
            double radius = (2.15 - 1.25 * part * part) * site.Between(0.93, 1.07);
            (double x, double z) = site.GetPlace(angle, lean * part);
            lumps.Add(new Lump(x, floor + part * (height - 1), z, radius, 1.2, radius * 0.72, turn, 0.3));
        }

        return lumps;
    }

    /// <summary>Flat, round stones on top of each other on the bank, each a little beside the one below.</summary>
    private static List<Lump>? GetBalancedStones(Site site, double angle)
    {
        (double x, double z) = site.GetPlace(angle, site.GetEdge(angle) + 1.7);
        if (site.GetFloor((x, z)) is not { } floor)
        {
            return null;
        }

        int count = 3 + (int)(site.NextRandom() * 1.99f);
        double length = site.Between(2.0, 2.3);
        double top = floor - 0.4;
        List<Lump> lumps = new List<Lump>();
        for (int number = 0; number < count; number++)
        {
            // The third one is larger than the one below it. That makes the stack look daring.
            double halfLength = length * (number == 2 ? 1.25 : 1) * site.Between(0.92, 1.05);
            double halfHeight = number == 0 ? 1.1 : halfLength * site.Between(0.58, 0.75);
            double overlap = number == 0 ? 0 : 0.15;
            lumps.Add(new Lump(
                x, top + halfHeight - overlap, z, halfLength, halfHeight, halfLength * site.Between(0.8, 0.95), site.NextRandom() * Math.PI, site.Between(-0.08, 0.08), Squareness: 2.1));
            top += 2 * halfHeight - overlap;
            x += site.Between(-0.35, 0.35);
            z += site.Between(-0.35, 0.35);
            length *= 0.8;
        }

        return lumps;
    }

    /// <summary>A small rocky island. MagicalPlan grows a tree on it.</summary>
    private static List<Lump>? GetIsland(Site site, double angle)
    {
        if (GetShallowFloor(site) is not { } floor)
        {
            return null;
        }

        double top = site.Surface + site.Between(1.25, 1.6);
        double halfHeight = (top - floor + 1) / 2;
        List<Lump> lumps = new List<Lump> { new Lump(site.X, top - halfHeight, site.Z, 2.3, halfHeight, 1.95, angle) };
        for (int number = 0; number < 3; number++)
        {
            (double x, double z) = site.GetPlace(angle + number * 2.1 + site.Between(-0.4, 0.4), site.Between(1.8, 2.3));
            double radius = site.Between(0.8, 1.2);
            lumps.Add(new Lump(x, site.Surface - 0.4, z, radius, site.Surface - floor + 0.4, radius * 0.8, site.NextRandom() * Math.PI));
        }

        return lumps;
    }

    /// <summary>A bent wall of rock on one side. Its top reaches out over the water like a roof.</summary>
    private static List<Lump>? GetOverhang(Site site, double angle)
    {
        const int steps = 5;
        const double halfWidth = 0.85;
        double height = site.Between(4.4, 5.4);
        List<Lump> lumps = new List<Lump>();
        for (int step = -steps; step <= steps; step++)
        {
            double part = (double)step / steps;
            double place = angle + halfWidth * part;
            double edge = site.GetEdge(place);
            if (site.GetFloor(site.GetPlace(place, edge + 1.6)) is not { } floor)
            {
                return null;
            }

            // Highest in the middle, and lower and without a roof at both ends.
            double wallHeight = height * (1 - 0.45 * part * part) + site.Between(-0.3, 0.3);
            double roof = 2.9 * (1 - part * part);
            void Add(double distance, double y, double halfLength, double halfHeight)
            {
                (double x, double z) = site.GetPlace(place, distance);
                lumps.Add(new Lump(x, y, z, halfLength * site.Between(0.92, 1.1), halfHeight, 1.25, place));
            }

            Add(edge + 1.7, floor + wallHeight * 0.3, 1.35, wallHeight * 0.3 + 0.9);
            Add(edge + 1.3, floor + wallHeight * 0.7, 1.35, wallHeight * 0.32);
            Add(edge + 1.3 - roof / 2, floor + wallHeight, 1.35 + roof / 2, site.Between(0.75, 1.0));
        }

        return lumps;
    }

    /// <summary>The top of the ground below the middle of the pond, or null if the water is deep there.</summary>
    private static double? GetShallowFloor(Site site)
    {
        const int deepest = 3;
        bool isShallow = site.Pond.Bottoms.TryGetValue(((int)Math.Floor(site.X), (int)Math.Floor(site.Z)), out int bottom) && site.Pond.Water - bottom <= deepest;
        return isShallow ? bottom + 1 : null;
    }

    // ------------------------------------------------------------------ Building

    /// <summary>Joins the lumps to one stone.</summary>
    /// <returns>Null if something is in the way.</returns>
    private static List<ShapeBlock>? Build(Site site, List<Lump> lumps)
    {
        double GetReach(Lump lump) => Math.Max(lump.HalfLength, Math.Max(lump.HalfWidth, lump.HalfHeight)) * 1.2 + 0.5;
        int firstX = (int)Math.Floor(lumps.Min(lump => lump.X - GetReach(lump)));
        int firstZ = (int)Math.Floor(lumps.Min(lump => lump.Z - GetReach(lump)));
        int sizeX = (int)Math.Ceiling(lumps.Max(lump => lump.X + GetReach(lump))) - firstX;
        int sizeZ = (int)Math.Ceiling(lumps.Max(lump => lump.Z + GetReach(lump))) - firstZ;
        int top = (int)Math.Ceiling(lumps.Max(lump => lump.Y + GetReach(lump)));

        // The lowest layer has to lie in the ground, also below deep water.
        int lowest = int.MaxValue;
        for (int column = 0; column < sizeX * sizeZ; column++)
        {
            lowest = Math.Min(lowest, site.GetColumn(firstX + column % sizeX, firstZ + column / sizeX)?.Ground ?? site.Pond.Water);
        }

        Sculpture stone = new Sculpture(firstX, lowest - 1, firstZ, sizeX, top - lowest + 1, sizeZ);
        foreach (Lump lump in lumps)
        {
            Fill(stone, lump, GetReach(lump), site.NextRandom() * 2 * Math.PI, site.NextRandom() * 2 * Math.PI);
        }

        List<ShapeBlock> blocks = stone.Finish((x, y, z) => y <= (site.GetColumn(x, z)?.Ground ?? -1), SmallBoulder.Rock);
        bool fits = blocks.Count > 0 && blocks.TrueForAll(block =>
            site.GetColumn(block.X, block.Z) != null
            && !site.Taken.Contains((block.X, block.Y, block.Z))
            && Math.Max(Math.Abs(block.X + 0.5 - site.X), Math.Abs(block.Z + 0.5 - site.Z)) <= Reach);
        return fits ? blocks : null;
    }

    private static void Fill(Sculpture stone, Lump lump, double reach, double firstPhase, double secondPhase)
    {
        (double firstX, double firstY, double firstZ) = stone.GetPosition(0, 0, 0);
        int GetCell(double position, double first) => (int)Math.Floor((position - first) * CellGrid.CellsPerBlock);
        for (int cellX = Math.Max(0, GetCell(lump.X - reach, firstX)); cellX < Math.Min(stone.Grid.SizeX, GetCell(lump.X + reach, firstX) + 1); cellX++)
        {
            for (int cellZ = Math.Max(0, GetCell(lump.Z - reach, firstZ)); cellZ < Math.Min(stone.Grid.SizeZ, GetCell(lump.Z + reach, firstZ) + 1); cellZ++)
            {
                for (int cellUp = Math.Max(0, GetCell(lump.Y - reach, firstY)); cellUp < Math.Min(stone.Grid.SizeUp, GetCell(lump.Y + reach, firstY) + 1); cellUp++)
                {
                    (double x, double y, double z) = stone.GetPosition(cellX, cellUp, cellZ);
                    double along = (x - lump.X) * Math.Cos(lump.Turn) + (z - lump.Z) * Math.Sin(lump.Turn);
                    double across = (z - lump.Z) * Math.Cos(lump.Turn) - (x - lump.X) * Math.Sin(lump.Turn);
                    double up = y - lump.Y;
                    double angle = Math.Atan2(across, along);
                    double edge = 1 + 0.09 * Math.Sin(2 * angle + firstPhase + up) + 0.07 * Math.Sin(3 * angle + secondPhase - 1.5 * up);

                    // Between a ball and a box, like the small boulders.
                    double distance = Math.Pow(Math.Abs(along) / lump.HalfLength, lump.Squareness)
                        + Math.Pow(Math.Abs(across) / lump.HalfWidth, lump.Squareness)
                        + Math.Pow(Math.Abs(up - lump.Tilt * along) / lump.HalfHeight, lump.Squareness);
                    if (Math.Pow(distance, 1 / lump.Squareness) <= edge)
                    {
                        stone.Grid.Set(cellX, cellUp, cellZ, SmallBoulder.Rock);
                    }
                }
            }
        }
    }
}
