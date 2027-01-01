using System;
using System.Collections.Generic;
using System.Linq;
using Wildwood;

/// <summary>Checks what makes magical ponds special: the depth, the rock formations and the weapon.</summary>
internal static class MagicPondChecks
{
    private static readonly (int X, int Z)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    public static void Run(Action<List<ShapeBlock>, Func<int, int, int, bool>, string> checkIsCarried)
    {
        CheckChoice();
        CheckBanks();
        CheckDeepPonds();
        CheckFormations(checkIsCarried);
    }

    private static void Check(bool isCorrect, string rule)
    {
        if (!isCorrect)
        {
            throw new Exception("Check failed: " + rule);
        }
    }

    private static void CheckChoice()
    {
        List<PondFeatures> all = Enumerable.Range(0, 20000).Select(number => PondFeatures.Choose(319151634, number % 200, number / 200)).ToList();
        List<PondFeatures> deep = all.Where(features => features.Depth > 0).ToList();
        foreach (PondFormation formation in Enum.GetValues<PondFormation>())
        {
            double share = all.Count(features => features.Formation == formation) / (double)all.Count;
            Check(share is > 0.06 and < 0.3, $"the formation {formation} must be neither missing nor everywhere, but its share is {share:P0}");
        }

        double deepShare = deep.Count / (double)all.Count;
        double weaponShare = deep.Count(features => features.HasWeapon) / (double)deep.Count;
        Check(deepShare is > 0.42 and < 0.48, "almost half of the magical ponds must be deep");
        Check(weaponShare is > 0.18 and < 0.22, "one deep pond in five must have a weapon");
        Check(deep.Min(features => features.Depth) == PondFeatures.SmallestDepth && deep.Max(features => features.Depth) == PondFeatures.LargestDepth, "all depths must be possible");
        Check(all.TrueForAll(features => features.Depth > 0 || (features.Formation != PondFormation.None && !features.HasWeapon)), "every pond must have something special");
        Check(all.TrueForAll(features => PondFeatures.FromNote(features.ToNote()) == features), "the saved note must give the same features");
        Check(PondFeatures.FromNote(null) == new PondFeatures(PondFormation.None, 0, false), "an older pond must have nothing special");
        Check(PondFeatures.Choose(1, 2, 3, mayBeDeep: false).Depth == 0, "a pond above a cave must not be deep");
        Console.WriteLine($"Of 20000 magical ponds, {deepShare:P0} should be deep, and {weaponShare:P0} of those have a weapon.");
    }

    /// <summary>The mod Terrain Slabs lowers the edge of every step. So no such edge may hold the water.</summary>
    private static void CheckBanks()
    {
        int ponds = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            Random random = new Random(seed);

            // Half of the land is one block lower, so many ponds would touch the step.
            int GetGround(int x, int z) => x + (z >> 2) > 5 + seed % 6 ? 99 : 100;
            bool IsSolid(int x, int y, int z) => y <= GetGround(x, z);
            if (PondShape.TryPlan(0, 0, () => (float)random.NextDouble(), GetGround, IsSolid) is not { } pond)
            {
                continue;
            }

            ponds++;
            foreach ((int x, int z) in pond.Bottoms.Keys)
            {
                foreach ((int stepX, int stepZ) in Sides.Where(side => !pond.Bottoms.ContainsKey((x + side.X, z + side.Z))))
                {
                    bool isEdge = Sides.Any(side =>
                        !pond.Bottoms.ContainsKey((x + stepX + side.X, z + stepZ + side.Z)) && !IsSolid(x + stepX + side.X, pond.Water, z + stepZ + side.Z));
                    Check(!isEdge, $"the bank of pond {seed} must not be the edge of a step");
                }
            }
        }

        Check(ponds > 20, "ponds beside a step must still be possible");
    }

    private static void CheckDeepPonds()
    {
        int planned = 0;
        for (int seed = 0; seed < 150; seed++)
        {
            Random random = new Random(seed);
            float Next() => (float)random.NextDouble();
            if (PlanPond(seed, Next) is not { } pond)
            {
                continue;
            }

            int depth = PondFeatures.SmallestDepth + seed % (PondFeatures.LargestDepth - PondFeatures.SmallestDepth + 1);
            bool IsGround(int x, int y, int z) => y <= GetGround(seed, x, z);
            PondShape? deep = pond.Deepen(depth, Next, IsGround);
            Check(deep != null, $"pond {seed} must become deep in solid ground");
            planned++;
            Check(deep!.Water - deep.Bottoms.Values.Min() == depth, $"pond {seed} must be {depth} blocks deep");
            Check(deep.Bottoms.Values.Count(bottom => bottom == deep.Water - depth) >= 4, $"pond {seed} must have a bottom, not only a hole");
            Check(deep.Bottoms.Keys.ToHashSet().SetEquals(pond.Bottoms.Keys), $"the outline of pond {seed} must stay");
            foreach (((int x, int z), int bottom) in deep.Bottoms)
            {
                foreach ((int stepX, int stepZ) in Sides)
                {
                    bool isPond = deep.Bottoms.TryGetValue((x + stepX, z + stepZ), out int bottomBeside);
                    for (int y = bottom + 1; y <= deep.Water; y++)
                    {
                        Check((isPond && y > bottomBeside) || (isPond && y <= bottomBeside) || IsGround(x + stepX, y, z + stepZ), $"pond {seed} must be closed at every depth");
                    }

                    Check(isPond || deep.Water - bottom <= 3, $"pond {seed} must keep its shallow edge");
                }
            }

            // A cave one block behind the wall, halfway down, and one just below the bottom.
            int wallX = deep.Bottoms.Where(column => deep.Water - column.Value > depth / 2).Max(column => column.Key.X) + 2;
            int wallZ = deep.Bottoms.Where(column => deep.Water - column.Value > depth / 2).MaxBy(column => column.Key.X).Key.Z;
            int caveY = deep.Water - depth / 2;
            Check(IsRefused(pond, depth, (x, y, z) => IsGround(x, y, z) && !(x == wallX && Math.Abs(z - wallZ) <= 1 && Math.Abs(y - caveY) <= 1)), $"pond {seed} must not open a cave at its side");
            Check(IsRefused(pond, depth, (x, y, z) => IsGround(x, y, z) && y != deep.Water - depth - 2), $"pond {seed} must not lie right above a cave");
        }

        Check(planned > 20, "there must be enough deep ponds for this check");
        Console.WriteLine($"{planned} deep ponds are closed on all sides.");
    }

    // The shape is random. So ask often, because a single one could just miss the cave.
    private static bool IsRefused(PondShape pond, int depth, Func<int, int, int, bool> isSolid)
    {
        Random random = new Random(1);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            PondShape? deep = pond.Deepen(depth, () => (float)random.NextDouble(), isSolid);
            if (deep != null && deep.Bottoms.Any(column => IsNearHole(column.Key, column.Value, deep, isSolid)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsNearHole((int X, int Z) column, int bottom, PondShape pond, Func<int, int, int, bool> isSolid)
    {
        return Enumerable.Range(bottom + 1, pond.Water - bottom).Any(y => Sides.Any(side =>
            !(pond.Bottoms.TryGetValue((column.X + side.X, column.Z + side.Z), out int beside) && y > beside) && !isSolid(column.X + side.X, y, column.Z + side.Z)))
            || !isSolid(column.X, bottom, column.Z)
            || !isSolid(column.X, bottom - 1, column.Z);
    }

    private static void CheckFormations(Action<List<ShapeBlock>, Func<int, int, int, bool>, string> checkIsCarried)
    {
        foreach (PondFormation formation in Enum.GetValues<PondFormation>().Where(formation => formation != PondFormation.None))
        {
            int wanted = 0;
            int built = 0;
            int trees = 0;
            int glowing = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                Random random = new Random(seed);
                float Next() => (float)random.NextDouble();
                if (PlanPond(seed, Next) is not { } pond)
                {
                    continue;
                }

                // Half of the ponds are deep, where that is possible.
                bool isDeep = seed % 2 == 0 && formation is not (PondFormation.LeaningRock or PondFormation.Island);
                pond = isDeep ? pond.Deepen(14, Next, (x, y, z) => y <= GetGround(seed, x, z)) ?? pond : pond;
                WaterColumn? GetColumn(int x, int z) => pond.Bottoms.TryGetValue((x, z), out int bottom) ? new WaterColumn(bottom, pond.Water) : new WaterColumn(GetGround(seed, x, z), -1);
                int GetLand(int x, int z) => GetColumn(x, z)!.Value.Ground;
                MagicalPlan plan = MagicalPlan.PlanPond(pond, GetColumn, Next, formation);
                string name = $"The pond {seed} with {formation}";
                wanted++;
                if (plan.Formation == PondFormation.None)
                {
                    continue;
                }

                built++;
                trees += plan.Tree != null ? 1 : 0;
                HashSet<(int X, int Y, int Z)> stones = new HashSet<(int X, int Y, int Z)>();
                foreach (List<ShapeBlock> stone in plan.FormationStones)
                {
                    Check(stone.TrueForAll(block => stones.Add((block.X, block.Y, block.Z))), $"{name} must not have two stones in one place");
                    checkIsCarried(stone, (x, y, z) => y <= GetLand(x, z), name);
                }

                int highest = stones.Max(block => block.Y) - pond.Water;
                Check(highest >= (formation == PondFormation.Island ? 1 : 3) && highest <= 14, $"{name} must be {highest} blocks high");
                foreach (List<ShapeBlock> thing in plan.Boulders.Append(plan.Roots).Append(plan.Tree?.Wood ?? new List<ShapeBlock>()))
                {
                    Check(!thing.Exists(block => stones.Contains((block.X, block.Y, block.Z))), $"{name} must not have other things in its stones");
                }

                checkIsCarried(plan.Tree?.Wood ?? new List<ShapeBlock>(), (x, y, z) => y <= GetLand(x, z) || stones.Contains((x, y, z)), $"{name}, its tree");
                Check(pond.Bottoms.Keys.Count(column => !stones.Contains((column.X, pond.Water, column.Z))) > pond.Bottoms.Count / 3, $"{name} must still show its water");
                Check(stones.All(block => Math.Max(Math.Abs(block.X), Math.Abs(block.Z)) <= RockFormations.Reach + 1), $"{name} must stay near its pond");
                List<(int X, int Y, int Z)> spots = RockFormations.FindGlowSpots(plan.FormationStones[0], pond.Water);
                glowing += spots.Count > 0 ? 1 : 0;
                Check(spots.TrueForAll(spot => !stones.Contains(spot) && stones.Contains((spot.X, spot.Y + 1, spot.Z))), $"{name} must carry its glowworms");
            }

            Console.WriteLine($"{formation}: {built} of {wanted} ponds got it, {trees} with a tree, {glowing} with places for glowworms.");
            Check(built >= wanted * 0.7, $"most ponds must have room for {formation}");
            Check(formation != PondFormation.Island || trees == built, "every island must have a tree");
        }
    }

    private static int GetGround(int seed, int x, int z)
    {
        return 100 + (int)Math.Round(0.6 * Math.Sin(x * 0.12 + seed) + 0.6 * Math.Sin(z * 0.1 + 2 * seed));
    }

    private static PondShape? PlanPond(int seed, Func<float> next)
    {
        return PondShape.TryPlan(0, 0, next, (x, z) => GetGround(seed, x, z), (x, y, z) => y <= GetGround(seed, x, z), 4.4);
    }
}
