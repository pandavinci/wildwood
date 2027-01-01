using System;
using System.Collections.Generic;
using System.Linq;

namespace Wildwood;

/// <summary>
/// The surroundings of a colossal monolith or of a magical pond: water, an ancient tree, roots and stones.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
/// <param name="Ponds">New ponds of still water.</param>
/// <param name="Boulders">One list of blocks for each stone.</param>
public sealed record MagicalPlan(List<PondShape> Ponds, AncientTree? Tree, List<ShapeBlock> Roots, List<List<ShapeBlock>> Boulders)
{
    /// <summary>The large stones that a magical pond really got.</summary>
    public PondFormation Formation { get; init; } = PondFormation.None;

    /// <summary>One list of blocks for each of these large stones.</summary>
    public List<List<ShapeBlock>> FormationStones { get; init; } = new List<List<ShapeBlock>>();

    /// <summary>Everything around a colossal monolith ends at this distance from its middle.</summary>
    public const int ColossalReach = 31;

    // Natural water with at least this many columns this close to the stone is its setting already.
    private const int WaterDistance = 17;
    private const int FewestWaterColumns = 10;

    // Ponds and the tree are never this close to the direction of the entrance (in radians).
    private const double FreeAngle = 0.75;

    // The new ponds are not the smallest ones, or they would be lost beside such a large stone.
    private const double SmallestPondRadius = 4.3;

    // Solid ground between a new pond and the stone, other water, and the first pond.
    private const int DistanceToPond = 2;

    // On uneven ground, many of the small boulders find no room. Then try more often.
    private const int FewestBoulders = 8;
    private const int MostBoulderGroups = 40;

    private const int TreeAttempts = 60;
    private const int PondAttempts = 160;

    /// <summary>Plans the surroundings of a colossal monolith. It gets water, an ancient tree, or both.</summary>
    /// <param name="x">The middle of the stone.</param>
    /// <param name="entranceAngle">Direction of the entrance: 0 is east, and a quarter circle is south.</param>
    /// <param name="stone">All blocks of the stone.</param>
    /// <param name="getColumn">Ground and water before anything is built. Null where nothing may be built.</param>
    /// <param name="canDig">True for columns of natural soil without anything on them.</param>
    /// <param name="isSolid">True if the block at x, height, z is full and solid.</param>
    public static MagicalPlan PlanColossal(
        int x,
        int z,
        double entranceAngle,
        HashSet<(int X, int Y, int Z)> stone,
        Func<int, int, WaterColumn?> getColumn,
        Func<int, int, bool> canDig,
        Func<int, int, int, bool> isSolid,
        Func<float> nextRandom)
    {
        bool hasWater = CountWater(x, z, getColumn) >= FewestWaterColumns;
        float choice = nextRandom();
        bool wantsPond = !hasWater && choice < 0.75f;
        bool wantsTree = hasWater ? choice < 0.7f : choice >= 0.3f;
        HashSet<(int X, int Z)> foot = new HashSet<(int X, int Z)>(stone.Select(block => (block.X, block.Z)));
        List<PondShape> ponds = new List<PondShape>();
        if (wantsPond)
        {
            PlanPonds(x, z, entranceAngle, foot, ponds, getColumn, canDig, isSolid, nextRandom);
        }

        // From here on, the new ponds are part of the land.
        WaterColumn? GetLand(int columnX, int columnZ)
        {
            PondShape? pond = ponds.Find(pond => pond.Bottoms.ContainsKey((columnX, columnZ)));
            return pond == null ? getColumn(columnX, columnZ) : new WaterColumn(pond.Bottoms[(columnX, columnZ)], pond.Water);
        }

        (int X, int Z)? treePlace = wantsTree || (!hasWater && ponds.Count == 0)
            ? FindTreePlace(x, z, entranceAngle, GetLand, nextRandom)
            : null;
        if (treePlace == null && !hasWater && ponds.Count == 0)
        {
            // There is no room for the tree. So at least try to get water.
            PlanPonds(x, z, entranceAngle, foot, ponds, getColumn, canDig, isSolid, nextRandom);
        }

        int middleGround = getColumn(x, z)?.Ground ?? stone.Min(block => block.Y);
        int GetGround(int columnX, int columnZ) => GetLand(columnX, columnZ)?.Ground ?? middleGround;
        HashSet<(int X, int Y, int Z)> taken = new HashSet<(int X, int Y, int Z)>(stone);
        List<ShapeBlock> roots = StoneRoots.Create(x, z, entranceAngle, GetGround, (blockX, y, blockZ) => stone.Contains((blockX, y, blockZ)), nextRandom);

        // No root where nothing may be built, for example at a ruin.
        roots.RemoveAll(block => GetLand(block.X, block.Z) == null);
        taken.UnionWith(roots.Select(block => (block.X, block.Y, block.Z)));
        AncientTree? tree = null;
        if (treePlace is { } place)
        {
            tree = AncientTree.Create(
                place.X, place.Z, isLarge: true, Math.Atan2(place.Z - z, place.X - x), GetGround, (blockX, y, blockZ) => taken.Contains((blockX, y, blockZ)), nextRandom);
            tree.Wood.RemoveAll(block => GetLand(block.X, block.Z) == null);
            taken.UnionWith(tree.Wood.Select(block => (block.X, block.Y, block.Z)));
        }

        WaterColumn? GetBoulderColumn(int columnX, int columnZ)
        {
            return StoneRoots.IsWay(entranceAngle, columnX - x, columnZ - z) ? null : GetLand(columnX, columnZ);
        }

        List<List<ShapeBlock>> boulders = new List<List<ShapeBlock>>();
        foreach (PondShape pond in ponds)
        {
            AddBouldersAtPond(boulders, pond, 2, GetBoulderColumn, taken, nextRandom);
        }

        int groups = 5 + (int)(nextRandom() * 2.99f);
        for (int number = 0; number < groups || (number < MostBoulderGroups && boulders.Count < FewestBoulders); number++)
        {
            double angle = nextRandom() * 2 * Math.PI;
            double distance = WoodShape.GetBetween(nextRandom, 10.5, 18.5);
            int count = 2 + (int)(nextRandom() * 2.99f);
            boulders.AddRange(SmallBoulder.PlanGroup(
                x + distance * Math.Cos(angle), z + distance * Math.Sin(angle), count, WoodShape.GetBetween(nextRandom, 0.8, SmallBoulder.LargestRadius), GetBoulderColumn, taken, nextRandom));
        }

        return new MagicalPlan(ponds, tree, roots, boulders);
    }

    /// <summary>Plans the surroundings of a magical pond that exists already.</summary>
    /// <param name="getColumn">Ground and water, with the pond.</param>
    /// <param name="formation">The large stones that it gets if there is room.</param>
    public static MagicalPlan PlanPond(
        PondShape pond, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom, PondFormation formation = PondFormation.None)
    {
        HashSet<(int X, int Y, int Z)> taken = new HashSet<(int X, int Y, int Z)>();
        (int x, int z) = GetMiddle(pond);
        List<ShapeBlock> stump = new List<ShapeBlock>();
        AncientTree? tree = null;
        List<List<ShapeBlock>> stones = RockFormations.Plan(formation, pond, getColumn, taken, nextRandom);
        formation = stones.Count == 0 ? PondFormation.None : formation;
        taken.UnionWith(stones.SelectMany(stone => stone).Select(block => (block.X, block.Y, block.Z)));

        // Something old at the water: a tree that leans over it, a flooded stump, or only stones.
        float choice = nextRandom();
        if (formation == PondFormation.Island)
        {
            tree = PlanIslandTree(x, z, stones[0], pond, getColumn, taken, nextRandom);
        }
        else if (choice < 0.45f && formation is PondFormation.None or PondFormation.BalancedStones)
        {
            double angle = nextRandom() * 2 * Math.PI;
            for (int attempt = 0; attempt < 12 && tree == null; attempt++, angle += Math.PI / 6)
            {
                tree = PlanLeaningTree(x, z, angle, pond, getColumn, taken, nextRandom);
            }
        }

        if (tree == null && choice < 0.8f)
        {
            List<(int X, int Z)> columns = pond.Bottoms.Keys.OrderBy(column => column).ToList();
            for (int attempt = 0; attempt < 20 && stump.Count == 0; attempt++)
            {
                (int stumpX, int stumpZ) = columns[(int)(nextRandom() * (columns.Count - 1))];
                List<ShapeBlock>? planned = SunkenWood.PlanStump(stumpX, stumpZ, getColumn, nextRandom);
                if (planned != null && !planned.Exists(block => taken.Contains((block.X, block.Y, block.Z))))
                {
                    stump = planned;
                }
            }
        }

        taken.UnionWith((tree?.Wood ?? stump).Select(block => (block.X, block.Y, block.Z)));
        List<List<ShapeBlock>> boulders = new List<List<ShapeBlock>>();
        AddBouldersAtPond(boulders, pond, 3 + (int)(nextRandom() * 1.99f), getColumn, taken, nextRandom);
        return new MagicalPlan(new List<PondShape> { pond }, tree, stump, boulders) { Formation = formation, FormationStones = stones };
    }

    /// <summary>A small old tree on the highest full blocks of the island.</summary>
    private static AncientTree? PlanIslandTree(
        int x,
        int z,
        List<ShapeBlock> island,
        PondShape pond,
        Func<int, int, WaterColumn?> getColumn,
        HashSet<(int X, int Y, int Z)> taken,
        Func<float> nextRandom)
    {
        HashSet<(int X, int Y, int Z)> full = new HashSet<(int X, int Y, int Z)>(island.Where(block => block.IsFull).Select(block => (block.X, block.Y, block.Z)));
        int GetGround(int columnX, int columnZ)
        {
            int ground = getColumn(columnX, columnZ)?.Ground ?? pond.Water;
            while (full.Contains((columnX, ground + 1, columnZ)))
            {
                ground++;
            }

            return ground;
        }

        return GetGround(x, z) < pond.Water
            ? null
            : AncientTree.Create(
                x, z, isLarge: false, nextRandom() * 2 * Math.PI, GetGround, (columnX, y, columnZ) => taken.Contains((columnX, y, columnZ)), nextRandom);
    }

    /// <summary>The middle of all columns of a pond.</summary>
    public static (int X, int Z) GetMiddle(PondShape pond)
    {
        return ((int)Math.Round(pond.Bottoms.Keys.Average(column => column.X)), (int)Math.Round(pond.Bottoms.Keys.Average(column => column.Z)));
    }

    /// <summary>True if a stone with this radius leaves a way for the water around it, and stands mostly on land.</summary>
    /// <param name="water">All columns with water around the stone.</param>
    /// <param name="isCovered">True for the columns below the stone.</param>
    public static bool KeepsWaterConnected(HashSet<(int X, int Z)> water, Func<int, int, bool> isCovered)
    {
        HashSet<(int X, int Z)> open = new HashSet<(int X, int Z)>(water.Where(column => !isCovered(column.X, column.Z)));
        return CountBodies(open) <= CountBodies(water);
    }

    private static int CountBodies(HashSet<(int X, int Z)> water)
    {
        int bodies = 0;
        HashSet<(int X, int Z)> known = new HashSet<(int X, int Z)>();
        foreach ((int X, int Z) start in water)
        {
            if (!known.Add(start))
            {
                continue;
            }

            bodies++;
            Queue<(int X, int Z)> next = new Queue<(int X, int Z)>(new[] { start });
            while (next.TryDequeue(out (int X, int Z) column))
            {
                foreach ((int stepX, int stepZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    (int X, int Z) beside = (column.X + stepX, column.Z + stepZ);
                    if (water.Contains(beside) && known.Add(beside))
                    {
                        next.Enqueue(beside);
                    }
                }
            }
        }

        return bodies;
    }

    private static int CountWater(int x, int z, Func<int, int, WaterColumn?> getColumn)
    {
        int count = 0;
        for (int offsetX = -WaterDistance; offsetX <= WaterDistance; offsetX++)
        {
            for (int offsetZ = -WaterDistance; offsetZ <= WaterDistance; offsetZ++)
            {
                bool isNear = offsetX * offsetX + offsetZ * offsetZ <= WaterDistance * WaterDistance;
                count += isNear && getColumn(x + offsetX, z + offsetZ) is { IsWet: true } ? 1 : 0;
            }
        }

        return count;
    }

    // ------------------------------------------------------------------ Ponds

    private static void PlanPonds(
        int x,
        int z,
        double entranceAngle,
        HashSet<(int X, int Z)> foot,
        List<PondShape> ponds,
        Func<int, int, WaterColumn?> getColumn,
        Func<int, int, bool> canDig,
        Func<int, int, int, bool> isSolid,
        Func<float> nextRandom)
    {
        // Columns that no pond may touch: the stone, and a strip of land around it, and around other water.
        bool IsFree(int columnX, int columnZ)
        {
            for (int column = 0; column < 25; column++)
            {
                int besideX = columnX + column % 5 - DistanceToPond;
                int besideZ = columnZ + column / 5 - DistanceToPond;
                bool isStoneBeside = Math.Max(Math.Abs(besideX - columnX), Math.Abs(besideZ - columnZ)) < DistanceToPond && foot.Contains((besideX, besideZ));
                if (isStoneBeside
                    || getColumn(besideX, besideZ) is not { IsWet: false }
                    || ponds.Exists(pond => pond.Bottoms.ContainsKey((besideX, besideZ))))
                {
                    return false;
                }
            }

            return !StoneRoots.IsWay(entranceAngle, columnX - x, columnZ - z) && canDig(columnX, columnZ);
        }

        int wanted = 2 + (int)(nextRandom() * 1.99f);
        for (int attempt = 0; attempt < PondAttempts && ponds.Count < wanted; attempt++)
        {
            double angle = ChooseAngle(entranceAngle, nextRandom);
            double distance = WoodShape.GetBetween(nextRandom, 11, 17);
            PondShape? pond = PondShape.TryPlan(
                x + (int)Math.Round(distance * Math.Cos(angle)),
                z + (int)Math.Round(distance * Math.Sin(angle)),
                nextRandom,
                (columnX, columnZ) => IsFree(columnX, columnZ) ? getColumn(columnX, columnZ)!.Value.Ground : -1,
                isSolid,
                attempt < PondAttempts / 2 ? SmallestPondRadius : 0.75 * SmallestPondRadius);
            if (pond != null)
            {
                ponds.Add(pond);
            }
        }
    }

    /// <summary>A direction beside the entrance or, less often, behind the stone. So visitors see what is there.</summary>
    private static double ChooseAngle(double entranceAngle, Func<float> nextRandom)
    {
        double part = nextRandom();
        double side = nextRandom() < 0.5f ? -1 : 1;
        return entranceAngle + side * (FreeAngle + part * part * (Math.PI - FreeAngle));
    }

    // ------------------------------------------------------------------ Trees

    /// <summary>The most level dry place at some distance from the stone, not in front of its entrance.</summary>
    private static (int X, int Z)? FindTreePlace(int x, int z, double entranceAngle, Func<int, int, WaterColumn?> getColumn, Func<float> nextRandom)
    {
        (int X, int Z)? best = null;
        int smallestStep = 4;
        for (int attempt = 0; attempt < TreeAttempts; attempt++)
        {
            double angle = ChooseAngle(entranceAngle, nextRandom);
            double distance = WoodShape.GetBetween(nextRandom, 15.5, 18.5);
            int treeX = x + (int)Math.Round(distance * Math.Cos(angle));
            int treeZ = z + (int)Math.Round(distance * Math.Sin(angle));
            int step = GetStepAround(treeX, treeZ, 4, getColumn);
            if (step < smallestStep)
            {
                smallestStep = step;
                best = (treeX, treeZ);
            }
        }

        return best;
    }

    /// <summary>The height difference around a column, or a large number where there is water or no free ground.</summary>
    private static int GetStepAround(int x, int z, int radius, Func<int, int, WaterColumn?> getColumn)
    {
        int lowest = int.MaxValue;
        int highest = 0;
        for (int offsetX = -radius; offsetX <= radius; offsetX++)
        {
            for (int offsetZ = -radius; offsetZ <= radius; offsetZ++)
            {
                if (offsetX * offsetX + offsetZ * offsetZ > radius * radius)
                {
                    continue;
                }

                if (getColumn(x + offsetX, z + offsetZ) is not { IsWet: false } column)
                {
                    return int.MaxValue;
                }

                lowest = Math.Min(lowest, column.Ground);
                highest = Math.Max(highest, column.Ground);
            }
        }

        return highest - lowest;
    }

    private static AncientTree? PlanLeaningTree(
        int x,
        int z,
        double angle,
        PondShape pond,
        Func<int, int, WaterColumn?> getColumn,
        HashSet<(int X, int Y, int Z)> taken,
        Func<float> nextRandom)
    {
        // The first dry place outwards from the middle of the pond with some land around it.
        for (double distance = 3; distance < PondShape.Reach + 1; distance += 0.5)
        {
            int treeX = x + (int)Math.Round(distance * Math.Cos(angle));
            int treeZ = z + (int)Math.Round(distance * Math.Sin(angle));
            bool isFree = Enumerable.Range(0, 9).All(number =>
                !taken.Contains((treeX + number % 3 - 1, (getColumn(treeX, treeZ)?.Ground ?? pond.Water) + 1, treeZ + number / 3 - 1)));
            if (isFree && GetStepAround(treeX, treeZ, 1, getColumn) <= 1)
            {
                return AncientTree.Create(
                    treeX,
                    treeZ,
                    isLarge: false,
                    angle + Math.PI,
                    (columnX, columnZ) => getColumn(columnX, columnZ)?.Ground ?? pond.Water,
                    (columnX, y, columnZ) => taken.Contains((columnX, y, columnZ)),
                    nextRandom);
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ Stones

    /// <summary>Loose groups of small stones on the bank, and some single ones in the water.</summary>
    private static void AddBouldersAtPond(
        List<List<ShapeBlock>> boulders,
        PondShape pond,
        int groups,
        Func<int, int, WaterColumn?> getColumn,
        HashSet<(int X, int Y, int Z)> taken,
        Func<float> nextRandom)
    {
        (int x, int z) = GetMiddle(pond);
        double angle = nextRandom() * 2 * Math.PI;
        for (int number = 0; number < groups; number++)
        {
            // From the middle outwards to the bank. Some groups lie half in the water.
            double distance = 1;
            while (distance < PondShape.Reach + 1
                && pond.Bottoms.ContainsKey(((int)Math.Floor(x + 0.5 + distance * Math.Cos(angle)), (int)Math.Floor(z + 0.5 + distance * Math.Sin(angle)))))
            {
                distance += 0.5;
            }

            distance += WoodShape.GetBetween(nextRandom, -0.6, 1.4);
            int count = 2 + (int)(nextRandom() * 2.99f);
            boulders.AddRange(SmallBoulder.PlanGroup(
                x + 0.5 + distance * Math.Cos(angle), z + 0.5 + distance * Math.Sin(angle), count, WoodShape.GetBetween(nextRandom, 0.9, 1.5), getColumn, taken, nextRandom));
            angle += WoodShape.GetBetween(nextRandom, 1.1, 2.4);
        }
    }
}
