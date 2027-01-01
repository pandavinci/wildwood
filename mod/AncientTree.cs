using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>One block of leaves. "Branchy" ones are the denser leaves near the branches.</summary>
public readonly record struct LeafBlock(int X, int Y, int Z, bool IsBranchy);

/// <summary>
/// The shape of a very old, living tree: a thick, twisted trunk with burls and a hollow, roots that spread over
/// the ground, and heavy limbs under a wide crown. The small kind leans over the water of a pond.
/// The wood is a coarse sculpture, see CellGrid, and the leaves are whole blocks. This file only does the math,
/// so that it can be tested without the game.
/// </summary>
/// <param name="Wood">The materials are those of WoodShape.</param>
public sealed record AncientTree(int X, int Ground, int Z, List<ShapeBlock> Wood, List<LeafBlock> Leaves)
{
    /// <summary>All parts of the large tree end at this distance from its middle.</summary>
    public const int LargeReach = 12;

    public const int SmallReach = 9;
    public const int LargestHeight = 22;

    private const int BlocksBelowGround = 4;

    /// <summary>The numbers that differ between the large and the small kind. All lengths are in blocks.</summary>
    private sealed record Measures(int Reach, double Radius, double Fork, double Lean, int Limbs, double LimbLength, double LimbRadius, int Roots, double RootLength, double Leaves);

    /// <summary>Grows a tree.</summary>
    /// <param name="isLarge">False: the small one, which leans.</param>
    /// <param name="direction">The large tree has no limb on the opposite side, because something stands there. The
    /// small one leans in this direction.</param>
    /// <param name="getGround">Height of the highest ground block of a column.</param>
    /// <param name="isTaken">True for blocks that something else already uses.</param>
    public static AncientTree Create(
        int x,
        int z,
        bool isLarge,
        double direction,
        Func<int, int, int> getGround,
        Func<int, int, int, bool> isTaken,
        Func<float> nextRandom)
    {
        double Between(double smallest, double largest) => WoodShape.GetBetween(nextRandom, smallest, largest);
        Measures measures = isLarge
            ? new Measures(LargeReach, Between(1.7, 2.1), Between(6.5, 8.5), Between(0.6, 1.5), 7, 7, 0.9, 7, 5.5, 3.1)
            : new Measures(SmallReach, Between(0.75, 0.95), Between(4.5, 5.5), Between(2.4, 3.2), 4, 3.0, 0.5, 5, 2.6, 2.1);
        int ground = getGround(x, z);
        int size = 2 * measures.Reach + 1;
        Sculpture wood = new Sculpture(x - measures.Reach, ground - BlocksBelowGround, z - measures.Reach, size, LargestHeight + BlocksBelowGround + 1, size);
        double floor = ground + 1;
        double middleX = x + 0.5;
        double middleZ = z + 0.5;
        double sway = Between(-0.5, 0.5) * measures.Radius;
        double phase = nextRandom() * 2 * Math.PI;

        // The middle of the trunk at a height. It bends to one side first, and then to the other one.
        (double X, double Z) GetTrunk(double up)
        {
            double part = Math.Clamp(up / measures.Fork, 0, 1.3);
            double along = measures.Lean * Math.Pow(part, 1.4);
            double across = sway * Math.Sin(part * Math.PI * 1.3);
            return (
                middleX + along * Math.Cos(direction) - across * Math.Sin(direction),
                middleZ + along * Math.Sin(direction) + across * Math.Cos(direction));
        }

        FillTrunk(wood, measures, floor, phase, GetTrunk);

        // Burls: round lumps on the bark.
        for (int number = 0; number < measures.Limbs; number++)
        {
            double angle = nextRandom() * 2 * Math.PI;
            double up = Between(1.5, measures.Fork);
            double radius = measures.Radius * Between(0.22, 0.38);
            (double trunkX, double trunkZ) = GetTrunk(up);
            double distance = measures.Radius * 0.85;
            wood.FillBall(trunkX + distance * Math.Cos(angle), floor + up, trunkZ + distance * Math.Sin(angle), radius, WoodShape.Upright);
        }

        for (int number = 0; number < measures.Roots; number++)
        {
            double angle = phase + (number + Between(-0.25, 0.25)) * 2 * Math.PI / measures.Roots;
            GrowRoot(wood, measures, middleX, middleZ, angle, getGround, nextRandom);
        }

        List<(double X, double Y, double Z, double Radius)> clusters = new List<(double X, double Y, double Z, double Radius)>();
        for (int number = 0; number < measures.Limbs; number++)
        {
            // The last limb goes straight up. The others share the circle.
            bool isTop = number == measures.Limbs - 1;
            double angle = phase + (number + Between(-0.3, 0.3)) * 2 * Math.PI / (measures.Limbs - 1);
            bool pointsBack = WoodShape.GetAngleBetween(angle, direction) > (isLarge ? 2.1 : 2.6);
            if (pointsBack && !isTop)
            {
                angle += Math.PI * 0.55;
            }

            double start = measures.Fork * (isTop ? 1 : Between(0.72, 1.02));
            (double startX, double startZ) = GetTrunk(start);
            double length = measures.LimbLength * Between(0.8, 1.1);

            // Low and steep limbs take turns, so that the crown is a dome and not a plate.
            double pitch = isTop ? 1.35 : number % 2 == 0 ? Between(0.2, 0.5) : Between(0.75, 1.1);
            GrowLimb(wood, startX, floor + start, startZ, angle, pitch, length, measures.LimbRadius, measures.Leaves, 0, clusters, nextRandom);
        }

        CutHollow(wood, measures, floor, direction + Between(0.8, 1.6), GetTrunk);
        bool IsSolid(int blockX, int y, int blockZ) => y <= getGround(blockX, blockZ) || isTaken(blockX, y, blockZ);
        List<ShapeBlock> blocks = wood.Finish(IsSolid, WoodShape.Upright);
        return new AncientTree(x, ground, z, blocks, GrowLeaves(x, z, measures.Reach, clusters, blocks, IsSolid, nextRandom));
    }

    private static void FillTrunk(Sculpture wood, Measures measures, double floor, double phase, Func<double, (double X, double Z)> getTrunk)
    {
        for (int cellUp = 0; cellUp < wood.Grid.SizeUp; cellUp++)
        {
            double up = wood.GetPosition(0, cellUp, 0).Y - floor;
            if (up < -1.5 || up > measures.Fork + 0.5)
            {
                continue;
            }

            (double trunkX, double trunkZ) = getTrunk(Math.Max(0, up));
            double part = Math.Max(0, up) / measures.Fork;

            // Wide at the ground, slim in the middle, and wide again where the limbs begin.
            double radius = measures.Radius * (0.86 + 0.55 * Math.Exp(-3.5 * part) + 0.16 * part * part);
            for (int cellX = 0; cellX < wood.Grid.SizeX; cellX++)
            {
                for (int cellZ = 0; cellZ < wood.Grid.SizeZ; cellZ++)
                {
                    (double x, _, double z) = wood.GetPosition(cellX, 0, cellZ);
                    double distance = Math.Sqrt((x - trunkX) * (x - trunkX) + (z - trunkZ) * (z - trunkZ));
                    double turned = Math.Atan2(z - trunkZ, x - trunkX) + 0.14 * up;
                    double furrows = 0.12 * Math.Cos(3 * turned + phase) + 0.07 * Math.Cos(8 * turned) + 0.05 * Math.Cos(13 * turned + phase);
                    if (distance <= radius * (1 + furrows))
                    {
                        wood.Grid.Set(cellX, cellUp, cellZ, WoodShape.Upright);
                    }
                }
            }
        }
    }

    /// <summary>A dark hole in the side of the trunk, as old trees have. It does not go through.</summary>
    private static void CutHollow(Sculpture wood, Measures measures, double floor, double angle, Func<double, (double X, double Z)> getTrunk)
    {
        double middleUp = measures.Fork * 0.42;
        double halfHeight = measures.Radius * 0.62;
        (double trunkX, double trunkZ) = getTrunk(middleUp);
        for (int cellX = 0; cellX < wood.Grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < wood.Grid.SizeZ; cellZ++)
            {
                for (int cellUp = 0; cellUp < wood.Grid.SizeUp; cellUp++)
                {
                    (double x, double y, double z) = wood.GetPosition(cellX, cellUp, cellZ);
                    double along = (x - trunkX) * Math.Cos(angle) + (z - trunkZ) * Math.Sin(angle);
                    double across = (z - trunkZ) * Math.Cos(angle) - (x - trunkX) * Math.Sin(angle);
                    double up = (y - floor - middleUp) / halfHeight;
                    double side = across / (0.34 * measures.Radius);
                    if (along > 0.35 * measures.Radius && along < 1.6 * measures.Radius && up * up + side * side < 1)
                    {
                        wood.Grid.Set(cellX, cellUp, cellZ, CellGrid.Empty);
                    }
                }
            }
        }
    }

    private static void GrowRoot(Sculpture wood, Measures measures, double middleX, double middleZ, double angle, Func<int, int, int> getGround, Func<float> nextRandom)
    {
        const double step = 0.2;
        double bend = WoodShape.GetBetween(nextRandom, -0.05, 0.05);
        double strength = WoodShape.GetBetween(nextRandom, 0.75, 1.1);
        double x = middleX + 0.6 * measures.Radius * Math.Cos(angle);
        double z = middleZ + 0.6 * measures.Radius * Math.Sin(angle);
        double length = measures.RootLength * strength;
        double ground = getGround((int)Math.Floor(x), (int)Math.Floor(z));
        for (double way = 0; way < length; way += step)
        {
            double part = way / length;

            // Follow the ground slowly, so that the root bends over a step and does not break.
            ground += 0.25 * (getGround((int)Math.Floor(x), (int)Math.Floor(z)) - ground);
            double height = 0.9 * measures.Radius * strength * Math.Exp(-3.2 * part) - 0.7 * part * part;
            double radius = measures.Radius * strength * (0.42 - 0.2 * part);
            for (double up = height; up > -0.6; up -= radius)
            {
                wood.FillBall(x, ground + 1 + up, z, radius, WoodShape.GetLying(angle));
            }

            angle += bend;
            x += step * Math.Cos(angle);
            z += step * Math.Sin(angle);
        }
    }

    private static void GrowLimb(
        Sculpture wood,
        double x,
        double y,
        double z,
        double angle,
        double pitch,
        double length,
        double radius,
        double leaves,
        int depth,
        List<(double X, double Y, double Z, double Radius)> clusters,
        Func<float> nextRandom)
    {
        const double step = 0.25;
        double turn = WoodShape.GetBetween(nextRandom, -0.09, 0.09);
        bool hasForked = false;
        bool hasLeaves = false;
        for (double way = 0; way < length; way += step)
        {
            double part = way / length;

            // Old limbs are never straight: every few steps they turn another way.
            if (nextRandom() < 0.12f)
            {
                turn = WoodShape.GetBetween(nextRandom, -0.13, 0.13);
            }

            angle += turn;
            pitch += 0.02 * (0.25 - pitch) + 0.06 * Math.Sin(3 * way);
            x += step * Math.Cos(pitch) * Math.Cos(angle);
            z += step * Math.Cos(pitch) * Math.Sin(angle);
            y += step * Math.Sin(pitch);
            byte material = Math.Abs(pitch) > 0.9 ? WoodShape.Upright : WoodShape.GetLying(angle);
            wood.FillBall(x, y, z, Math.Max(0.3, radius * (1 - 0.6 * part)), material);
            if (depth < 1 && !hasForked && part > 0.42)
            {
                hasForked = true;
                double side = nextRandom() < 0.5f ? -1 : 1;
                GrowLimb(wood, x, y, z, angle + side * WoodShape.GetBetween(nextRandom, 0.6, 1.1), pitch + 0.35, 0.6 * length, 0.6 * radius, 0.85 * leaves, depth + 1, clusters, nextRandom);
            }

            if (!hasLeaves && part > 0.6)
            {
                hasLeaves = true;
                clusters.Add((x, y + 1, z, 0.8 * leaves));
            }
        }

        clusters.Add((x, y + 0.5, z, leaves));
    }

    private static List<LeafBlock> GrowLeaves(
        int middleX,
        int middleZ,
        int reach,
        List<(double X, double Y, double Z, double Radius)> clusters,
        List<ShapeBlock> wood,
        Func<int, int, int, bool> isSolid,
        Func<float> nextRandom)
    {
        HashSet<(int X, int Y, int Z)> woodPlaces = new HashSet<(int X, int Y, int Z)>(wood.ConvertAll(block => (block.X, block.Y, block.Z)));
        Dictionary<(int X, int Y, int Z), bool> leaves = new Dictionary<(int X, int Y, int Z), bool>();
        foreach ((double x, double y, double z, double radius) in clusters)
        {
            int size = (int)Math.Ceiling(radius);
            for (int number = 0; number < (2 * size + 1) * (2 * size + 1) * (2 * size + 1); number++)
            {
                int blockX = (int)Math.Floor(x) + number % (2 * size + 1) - size;
                int blockY = (int)Math.Floor(y) + number / (2 * size + 1) % (2 * size + 1) - size;
                int blockZ = (int)Math.Floor(z) + number / (2 * size + 1) / (2 * size + 1) - size;
                double offsetX = blockX + 0.5 - x;
                double offsetY = (blockY + 0.5 - y) / 0.75;
                double offsetZ = blockZ + 0.5 - z;
                double distance = Math.Sqrt(offsetX * offsetX + offsetY * offsetY + offsetZ * offsetZ) / radius;

                // The edge is ragged, and always draw the number, so that every block is independent.
                bool isLeaf = distance + 0.35 * nextRandom() < 1.05;
                bool isInReach = Math.Abs(blockX - middleX) <= reach && Math.Abs(blockZ - middleZ) <= reach;
                (int X, int Y, int Z) place = (blockX, blockY, blockZ);
                if (isLeaf && isInReach && !woodPlaces.Contains(place) && !isSolid(blockX, blockY, blockZ))
                {
                    leaves[place] = leaves.GetValueOrDefault(place) || distance < 0.55;
                }
            }
        }

        // Keep only the leaves that hang on the wood, directly or on other leaves.
        List<LeafBlock> result = new List<LeafBlock>();
        HashSet<(int X, int Y, int Z)> known = new HashSet<(int X, int Y, int Z)>(woodPlaces);
        Queue<(int X, int Y, int Z)> open = new Queue<(int X, int Y, int Z)>(wood.ConvertAll(block => (block.X, block.Y, block.Z)));
        while (open.TryDequeue(out (int X, int Y, int Z) place))
        {
            foreach ((int stepX, int stepY, int stepZ) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
            {
                (int X, int Y, int Z) next = (place.X + stepX, place.Y + stepY, place.Z + stepZ);
                if (leaves.TryGetValue(next, out bool isBranchy) && known.Add(next))
                {
                    result.Add(new LeafBlock(next.X, next.Y, next.Z, isBranchy));
                    open.Enqueue(next);
                }
            }
        }

        return result;
    }
}
