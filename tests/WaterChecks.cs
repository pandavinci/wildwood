using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Wildwood;

/// <summary>Checks everything that WaterBody and WaterPlan decide, on made-up ponds, lakes, creeks and rivers.</summary>
public static class WaterChecks
{
    private const int Surface = 100;

    public static void Run(long worldSeed)
    {
        CheckSettings();
        CheckKinds();
        CheckLogsAcross(worldSeed);
        CheckCharacters(worldSeed);
        CheckPonds(worldSeed);
        CheckLongWater(worldSeed);
        CheckSunkenStones();
        CheckFormations();
    }

    private static void Check(bool isCorrect, string rule)
    {
        if (!isCorrect)
        {
            throw new Exception("Check failed: " + rule);
        }
    }

    // ------------------------------------------------------------------ Settings

    private static void CheckSettings()
    {
        WildwoodConfig old = JsonSerializer.Deserialize<WildwoodConfig>("{\"LogAcrossWaterAmount\": 2.5, \"BoulderAmount\": 0.5}")!;
        Check(old is { LogAcrossRiverAmount: 2.5, LogAcrossStillWaterAmount: 2.5, BoulderAmount: 0.5 }, "the old amount of logs must move into both new settings");
        string written = JsonSerializer.Serialize(old);
        Check(!written.Contains("LogAcrossWaterAmount") && written.Contains("LogAcrossRiverAmount"), "the old setting must not be written again");
        WildwoodConfig strange = new WildwoodConfig { LogAcrossRiverAmount = 99, LogAcrossStillWaterAmount = -1 };
        strange.LimitValues();
        Check(strange is { LogAcrossRiverAmount: 5, LogAcrossStillWaterAmount: 0 }, "impossible amounts of logs must be limited");
    }

    // ------------------------------------------------------------------ Kinds of water, and logs across

    private static bool IsWinding(int x, int z, double width)
    {
        return Math.Abs(z - 1008 - 6 * Math.Sin(x * 0.05)) < width / 2;
    }

    private static void CheckKinds()
    {
        foreach ((double width, WaterKind kind) in new[]
        {
            (2.0, WaterKind.Creek), (4.0, WaterKind.Creek), (7.0, WaterKind.River), (12.0, WaterKind.River), (15.0, WaterKind.River), (24.0, WaterKind.Lake),
        })
        {
            List<WaterBody> bodies = WaterBody.FindAll(320, 992, (x, z) => IsWinding(x, z, width));
            Check(bodies.Count == 1 && bodies[0].Kind == kind, $"long water of width {width} must be a {kind}");
        }

        // Long means longer than a chunk. Everything shorter is a pond, also if it is narrow.
        Check(WaterBody.FindAll(320, 992, (x, z) => x is >= 325 and < 355 && z is 1000 or 1001 && x is >= 325 and < 355).Single().Kind == WaterKind.Pond, "short water must be a pond");
        WaterBody creek = WaterBody.FindAll(320, 992, (x, z) => z is >= 1000 and < 1004).Single();
        Check(creek.GetWidth(330, 1002, 6) == 4 && creek.GetWidth(330, 1002, 3) == 3, "the width must go across the water");
    }

    private static void CheckLogsAcross(long worldSeed)
    {
        double GetShare(double width, double amount)
        {
            int chunks = 0;
            int chunksWithLog = 0;
            for (int chunkX = 10; chunkX < 1010; chunkX++)
            {
                foreach (WaterBody body in WaterBody.FindAll(chunkX * 32, 992, (x, z) => IsWinding(x, z, width)))
                {
                    chunks++;
                    chunksWithLog += body.GetsLogAcross(worldSeed, chunkX * 32, 992, amount) ? 1 : 0;
                }
            }

            return (double)chunksWithLog / chunks;
        }

        double river = GetShare(9, 1);
        double creek = GetShare(3, 1);
        Console.WriteLine($"{river:P1} of the river chunks and {creek:P1} of the creek chunks search a place for a log across.");
        Check(river is > 0.17 and < 0.23, "about 1 river chunk in 5 must search a place for a log");
        Check(creek is > 0.02 and < 0.06, "creeks must rarely get a log");
        Check(GetShare(9, 0) == 0 && GetShare(3, 0) == 0, "an amount of 0 must mean no logs");
        for (int chunk = 0; chunk < 100; chunk++)
        {
            int startX = chunk % 10 * 32;
            int startZ = chunk / 10 * 32;
            foreach (WaterBody body in WaterBody.FindAll(startX, startZ, (x, z) => (x - 150) * (x - 150) + (z - 150) * (z - 150) < 70 * 70))
            {
                Check(body.Kind == WaterKind.Lake && !body.GetsLogAcross(worldSeed, startX, startZ, 5), "a lake must never get a log across");
            }
        }
    }

    private static void CheckCharacters(long worldSeed)
    {
        Check(WaterCharacter.All.Sum(character => character.Weight) == 100, "the weights of the characters must add up to 100");
        int[] counts = new int[WaterCharacter.All.Length];
        for (int number = 0; number < 5000; number++)
        {
            counts[WaterCharacter.ChooseForPond(worldSeed, (number * 37, number * 91))]++;
        }

        for (int character = 0; character < counts.Length; character++)
        {
            double share = counts[character] / 50.0;
            Check(Math.Abs(share - WaterCharacter.All[character].Weight) < 3, $"{share} % of the ponds are {WaterCharacter.All[character].Name}");
        }
    }

    // ------------------------------------------------------------------ What lies in the water

    private static void CheckPonds(long worldSeed)
    {
        int ponds = 0;
        int withLogAcross = 0;
        int withStones = 0;
        int withBranches = 0;
        int branchesAbove = 0;
        int branches = 0;
        int stones = 0;
        int logs = 0;
        int stumps = 0;
        int flatRocks = 0;
        for (int seed = 0; seed < 700; seed++)
        {
            // Somewhere in a chunk, so that many ponds lie in two or four chunks.
            Random random = new Random(seed);
            int middleX = 64 * (seed % 40) + 64 + random.Next(32);
            int middleZ = 64 * (seed / 40) + 64 + random.Next(32);
            int GetGround(int x, int z) => Surface + (int)Math.Round(0.7 * Math.Sin((x - middleX) * 0.15 + seed) + 0.7 * Math.Sin((z - middleZ) * 0.13 + 2 * seed));
            PondShape? pond = PondShape.TryPlan(middleX, middleZ, () => (float)random.NextDouble(), GetGround, (x, y, z) => y <= GetGround(x, z));
            if (pond == null)
            {
                continue;
            }

            ponds++;
            WaterColumn? GetColumn(int x, int z)
            {
                return pond.Bottoms.TryGetValue((x, z), out int bottom) ? new WaterColumn(bottom, pond.Water) : new WaterColumn(GetGround(x, z), -1);
            }

            int chunksWithLog = 0;
            int chunksWithPlan = 0;
            for (int chunk = 0; chunk < 9; chunk++)
            {
                int startX = (middleX / 32 + chunk % 3 - 1) * 32;
                int startZ = (middleZ / 32 + chunk / 3 - 1) * 32;
                foreach (WaterBody body in WaterBody.FindAll(startX, startZ, (x, z) => pond.Bottoms.ContainsKey((x, z))))
                {
                    Check(body.Kind == WaterKind.Pond && body.Columns.Count == pond.Bottoms.Count, "every chunk must see the whole pond");
                    chunksWithLog += body.GetsLogAcross(worldSeed, startX, startZ, 1) ? 1 : 0;
                    WaterCharacter character = WaterCharacter.All[WaterCharacter.ChooseForPond(worldSeed, body.FirstColumn)];
                    WaterPlan plan = CreatePlan(body, character, startX, startZ, 1, seed, GetColumn);
                    if (Count(plan) == 0)
                    {
                        continue;
                    }

                    chunksWithPlan++;
                    CheckPlan(plan, body, GetColumn);
                    Check(Count(CreatePlan(body, character, startX, startZ, 1, seed, GetColumn)) == Count(plan), "the same water must always come out the same");
                    Check(Count(CreatePlan(body, character, startX, startZ, 0, seed, GetColumn)) == 0, "an amount of 0 must mean nothing");
                    stones += plan.Boulders.Count;
                    withStones += plan.Boulders.Count > 0 ? 1 : 0;
                    branches += plan.Branches.Count;
                    withBranches += plan.Branches.Count > 0 ? 1 : 0;
                    branchesAbove += plan.Branches.Count(branch => branch.Exists(block => block.Y > pond.Water));
                    stumps += plan.Wood.Count(wood => wood.IsStump);
                    logs += plan.Wood.Count(wood => !wood.IsStump);
                    flatRocks += plan.FlatRocks.Count;
                }
            }

            Check(chunksWithLog <= 1 && chunksWithPlan <= 1, "only one chunk may put something into a pond");
            withLogAcross += chunksWithLog;
        }

        Console.WriteLine($"Of {ponds} ponds, {withLogAcross} may get a log across, {withStones} have stones ({(double)stones / ponds:F1} on average), "
            + $"{withBranches} have branches ({branches}, {branchesAbove} of them above the water). There are {logs} sunken logs, {stumps} stumps and {flatRocks} flat rocks.");
        Check(ponds > 200, "there must be enough ponds for this test");
        Check(withLogAcross < ponds * 0.07, "few ponds may get a log across");
        Check(withStones > ponds * 0.85 && withBranches > ponds * 0.6, "nearly all ponds must have stones, and most must have branches");
        Check(branchesAbove > branches * 0.4 && branchesAbove < branches * 0.95, "many branches must reach out of the water, but not all");
        Check(logs > stumps / 4 && stumps > logs / 4, "there must be both logs and stumps in the water");
    }

    private static int Count(WaterPlan plan)
    {
        return plan.Boulders.Concat(plan.FlatRocks).Concat(plan.Formation).Sum(shape => shape.Count) + 1000 * plan.Branches.Sum(shape => shape.Count) + 1000000 * plan.Wood.Sum(wood => wood.Shape.Count);
    }

    private static WaterPlan CreatePlan(
        WaterBody body, WaterCharacter character, int startX, int startZ, double amount, int seed, Func<int, int, WaterColumn?> getColumn, bool isRavine = false)
    {
        // Below the edge of the wide ravine is room, up to 4 blocks above the water.
        Random random = new Random(seed);
        return WaterPlan.Create(
            body, character, startX, startZ, amount, amount, getColumn,
            (x, y, z) => y > getColumn(x, z)!.Value.Ground || (isRavine && y is >= Surface and < Surface + 4),
            () => (float)random.NextDouble());
    }

    private static void CheckLongWater(long worldSeed)
    {
        // The ground falls slowly from the bank to the middle.
        foreach ((string name, double width, int deepest) in new[]
        {
            ("creek", 3.0, 1), ("wide creek", 4.8, 2), ("narrow river", 6.0, 2), ("river", 10.0, 3),
            ("changing river", 9.0, 3), ("narrow ravine", 4.0, 2), ("broad narrow-walled ravine", 9.0, 3),("wide ravine", 4.0, 2), ("lake shore", 60.0, 8), ("open lake", 600.0, 8),
        })
        {
            bool isRavine = name.Contains("ravine");
            bool isStill = name.Contains("lake");
            int stumps = 0;
            int flatRocks = 0;
            int withWood = 0;
            int jumbles = 0;
            WaterColumn? GetColumn(int x, int z)
            {
                // The changing river is between 4 and 14 blocks wide.
                double half = name == "changing river" ? 4.5 + 2.5 * Math.Sin(x * 0.07) : width / 2;
                double toBank = half - Math.Abs(z - 1008 - 6 * Math.Sin(x * 0.05));
                return toBank > 0
                    ? new WaterColumn(Surface - 1 - Math.Min(deepest - 1, (int)(toBank * 0.6)), Surface)
                    : new WaterColumn(Surface + (isRavine ? 7 : 0) + (int)Math.Min(1, -toBank / 7), -1);
            }

            int pieces = 0;
            int bodies = 0;
            double milliseconds = 0;
            double slowest = 0;
            HashSet<(int X, int Z)> closedInWest = new HashSet<(int X, int Z)>();
            for (int chunkX = 10; chunkX < 210; chunkX++)
            {
                int startX = chunkX * 32;
                int startZ = name == "lake shore" ? 1024 : 992;
                Stopwatch watch = Stopwatch.StartNew();
                List<WaterBody> waters = WaterBody.FindAll(startX, startZ, (x, z) => GetColumn(x, z)!.Value.IsWet);
                List<WaterPlan> plans = waters.ConvertAll(body => CreatePlan(
                    body, WaterCharacter.All[WaterCharacter.ChooseForArea(worldSeed, startX, startZ)], startX, startZ, 1, chunkX, GetColumn, name == "wide ravine"));
                double time = watch.Elapsed.TotalMilliseconds;
                if (chunkX >= 20)
                {
                    // The first chunks also contain the time for starting up.
                    milliseconds += time;
                    slowest = Math.Max(slowest, time);
                }

                for (int number = 0; number < plans.Count; number++)
                {
                    WaterPlan plan = plans[number];
                    CheckPlan(plan, waters[number], GetColumn);
                    pieces += plan.Boulders.Count + plan.FlatRocks.Count + plan.Branches.Count + plan.Wood.Count;
                    bodies++;
                    stumps += plan.Wood.Count(wood => wood.IsStump);
                    flatRocks += plan.FlatRocks.Count;
                    withWood += plan.Branches.Count + plan.Wood.Count > 0 ? 1 : 0;
                    jumbles += plan.HasJumble ? 1 : 0;
                    Check(!name.Contains("creek") || plan.Wood.Count == 0, "logs and stumps must not close a creek");
                    HashSet<(int X, int Z)> closed = GetClosedColumns(plan, waters[number]);
                    Check(isStill || StaysOpen(waters[number], closed.Union(closedInWest)), $"{name}: the water must keep a free way at /tp ={startX} ={startZ}");
                    closedInWest = closed;
                }
            }

            double woodShare = (double)withWood / bodies;
            Console.WriteLine($"{name}: {(double)pieces / bodies:F1} pieces per chunk, {(double)flatRocks / bodies:F1} of them flat rocks. {woodShare:P0} of the chunks have wood, "
                + $"{jumbles} have a jumble, and there are {stumps} stumps. Planned in {milliseconds / 190:F2} ms on average, {slowest:F1} ms at most.");
            Check(name == "open lake" ? pieces == 0 : pieces > 1.5 * bodies, $"{name}: wrong number of stones and wood");
            Check(name == "open lake" || flatRocks > 0, $"{name}: there must be flat rocks");
            Check(name is "river" or "changing river" or "lake shore" ? stumps > 0 : stumps == 0, $"{name}: {stumps} stumps");
            Check(name == "wide ravine" ? woodShare is > 0.15 and < 0.6 : jumbles == 0, $"{name}: only some wide ravines may catch a jumble of wood");
            Check(!(name.Contains("creek") || name.Contains("narrow")) ||woodShare is > 0.03 and < 0.18, $"{name}: wood must be rare in narrow water");
            Check(name != "river" ||woodShare > 0.85, $"{name}: a wide river must have as much wood as before");
        }
    }

    /// <summary>
    /// All columns with something in them. The wood in a wide river and in a wide ravine does not count, because
    /// the water finds its way around it.
    /// </summary>
    private static HashSet<(int X, int Z)> GetClosedColumns(WaterPlan plan, WaterBody body)
    {
        IEnumerable<List<ShapeBlock>> shapes = plan.Boulders.Concat(plan.FlatRocks);
        if (!plan.HasJumble)
        {
            shapes = shapes.Concat(plan.Branches.Concat(plan.Wood.Select(wood => wood.Shape))
                .Where(wood => wood.Exists(block => body.Columns.Contains((block.X, block.Z)) && body.GetWidth(block.X, block.Z, 7) < 7)));
        }

        return shapes.SelectMany(shape => shape).Select(block => (block.X, block.Z)).ToHashSet();
    }

    /// <summary>True if water without anything in it leads from one end of the visible water to the other.</summary>
    /// <param name="closed">Those of two neighbouring chunks, because together they must not close the water either.</param>
    private static bool StaysOpen(WaterBody body, IEnumerable<(int X, int Z)> closed)
    {
        HashSet<(int X, int Z)> free = new HashSet<(int X, int Z)>(body.Columns);
        free.ExceptWith(closed);
        int last = body.Columns.Max(column => column.X);
        Queue<(int X, int Z)> open = new Queue<(int X, int Z)>(free.Where(column => column.X == body.Columns.Min(other => other.X)));
        while (open.TryDequeue(out (int X, int Z) column))
        {
            if (column.X == last)
            {
                return true;
            }

            foreach ((int stepX, int stepZ) in WaterBody.Sides)
            {
                (int X, int Z) next = (column.X + stepX, column.Z + stepZ);
                if (free.Remove(next))
                {
                    open.Enqueue(next);
                }
            }
        }

        return false;
    }

    /// <summary>Most stones in the water hardly reach out of it, and about 1 in 8 has a flat top to step on.</summary>
    private static void CheckSunkenStones()
    {
        int stones = 0;
        int high = 0;
        int tooHigh = 0;
        for (int seed = 0; seed < 3000; seed++)
        {
            Random random = new Random(seed);
            WaterColumn column = new WaterColumn(Surface - 1 - seed % 2, Surface);
            double radius = 0.7 + 0.9 * random.NextDouble();
            List<ShapeBlock>? stone = SmallBoulder.TryPlan(100.5, 100.5, radius, (x, z) => column, (_, _, _) => false, () => (float)random.NextDouble());
            if (stone == null)
            {
                continue;
            }

            HashSet<(int X, int Up, int Z)> cells = GetCells(stone);
            int top = cells.Max(cell => cell.Up) - (4 * Surface + 3);
            stones++;
            high += top >= 2 ? 1 : 0;
            tooHigh += top > 2 ? 1 : 0;
            Check(top != 2 || cells.Count(cell => cell.Up == cells.Max(other => other.Up)) >= 4, "a stone to step on must have a flat top");
            Check(cells.Min(cell => cell.Up) == 4 * (column.Ground + 1), "a stone must lie on the bottom");
        }

        Console.WriteLine($"{(double)high / stones:P1} of {stones} stones in the water stand out for stepping on them.");

        // CellGrid fills up nearly empty blocks, and that can add a cell on top.
        Check(tooHigh < stones * 0.01, $"{tooHigh} stones stand more than half a block above the water");
        Check(high > stones * 0.08 && high < stones * 0.17, "about 1 stone in 8 must be for stepping on");
    }

    /// <summary>Counts the rare rock formations at round ponds and at the shore of a lake.</summary>
    private static void CheckFormations()
    {
        int CountFormations(double radius, int chunks)
        {
            int formations = 0;
            WaterColumn? GetColumn(int x, int z)
            {
                double toBank = radius - Math.Sqrt((x - 1008) * (x - 1008) + (z - 1008) * (z - 1008));
                return toBank > 0 ? new WaterColumn(Surface - 1 - Math.Min(3, (int)(toBank * 0.5)), Surface) : new WaterColumn(Surface, -1);
            }

            // The chunk with the western bank.
            int startX = (int)(1008 - radius) / 32 * 32;
            WaterBody body = WaterBody.FindAll(startX, 992, (x, z) => GetColumn(x, z)!.Value.IsWet).Single();
            for (int seed = 0; seed < chunks; seed++)
            {
                WaterPlan plan = CreatePlan(body, WaterCharacter.All[5], startX, 992, 1, seed, GetColumn);
                CheckPlan(plan, body, GetColumn);
                formations += plan.Formation.Count > 0 ? 1 : 0;
            }

            return formations;
        }

        int atPonds = CountFormations(9, 2000);
        int atLakes = CountFormations(40, 2000);
        Console.WriteLine($"Of 2000 larger ponds, {atPonds} have a rock formation, and {atLakes} of 2000 chunks at a lake shore.");
        Check(atPonds is > 30 and < 110, "about 1 larger pond in 25 must have a rock formation");
        Check(atLakes is > 2 and < 25, "rock formations must be rare at lakes");
    }

    private static void CheckPlan(WaterPlan plan, WaterBody body, Func<int, int, WaterColumn?> getColumn)
    {
        HashSet<(int X, int Y, int Z)> blocks = new HashSet<(int X, int Y, int Z)>();
        foreach (List<ShapeBlock> shape in plan.Boulders.Concat(plan.FlatRocks).Concat(plan.Formation).Concat(plan.Branches).Concat(plan.Wood.Select(wood => wood.Shape)))
        {
            foreach (ShapeBlock block in shape)
            {
                Check(block.Y > getColumn(block.X, block.Z)!.Value.Ground, "nothing may replace the ground, or the water could flow out");
                Check(blocks.Add((block.X, block.Y, block.Z)), "two things must not share a block");
            }
        }

        foreach (List<ShapeBlock> rock in plan.FlatRocks)
        {
            Check(rock.TrueForAll(block => block.Y == getColumn(block.X, block.Z)!.Value.Ground + 1
                || rock.Exists(below => (below.X, below.Y, below.Z) == (block.X, block.Y - 1, block.Z))), "there must be no hole below a flat rock");
            Check(IsOnePiece(GetCells(rock)), "a flat rock must be one piece");
        }

        List<List<ShapeBlock>> stumps = plan.Wood.Where(wood => wood.IsStump).Select(wood => wood.Shape).ToList();
        Check(!stumps.Exists(stump => stumps.Exists(other => other != stump && other.Exists(block =>
            stump.Exists(near => Math.Abs(near.X - block.X) < 4 && Math.Abs(near.Z - block.Z) < 4)))), "two stumps must not stand beside each other");
        Check(!body.IsRunning || !stumps.SelectMany(stump => stump).Any(block =>
            body.Columns.Contains((block.X, block.Z)) && body.GetWidth(block.X, block.Z, 7) < 7), "stumps must not stand in narrow running water");

        foreach (List<ShapeBlock> branch in plan.Branches)
        {
            HashSet<(int X, int Up, int Z)> cells = GetCells(branch);
            Check(IsOnePiece(cells), "a branch must be one piece");
            Check(branch.Exists(block => StandsOnGround(block, getColumn)), "a branch must stick in the bottom");
            Check(cells.Count < 170, "a branch must be thin");
        }

        foreach (WoodInWater wood in plan.Wood)
        {
            CheckSunkenWood(wood.Shape, getColumn, wood.IsStump, plan.HasJumble);
        }
    }

    /// <summary>
    /// A log or stump is one piece, stands on the ground, and reaches out of the water. A log that the current
    /// has washed away only has to lie on the bottom.
    /// </summary>
    private static void CheckSunkenWood(List<ShapeBlock> wood, Func<int, int, WaterColumn?> getColumn, bool isStump, bool isDriftwood)
    {
        bool isOnBottom = wood.Exists(block => StandsOnGround(block, getColumn) && getColumn(block.X, block.Z)!.Value.IsWet);
        bool isOnBank = wood.Exists(block => StandsOnGround(block, getColumn) && !getColumn(block.X, block.Z)!.Value.IsWet);
        Check(IsOnePiece(GetCells(wood)), "wood in the water must be one piece");
        Check(isOnBottom && (isStump || isDriftwood || isOnBank), "wood in the water must rest on the bottom, and a log on the bank too");
        if (isDriftwood)
        {
            return;
        }

        int water = wood.Max(block => getColumn(block.X, block.Z)!.Value.Water);
        Check(wood.Exists(block => block.Y > water) && wood.Exists(block => block.Y <= water), "wood must be partly in the water and partly above it");
    }

    private static bool StandsOnGround(ShapeBlock block, Func<int, int, WaterColumn?> getColumn)
    {
        return block.Y == getColumn(block.X, block.Z)!.Value.Ground + 1 && block.Boxes.Exists(box => box.Up1 == 0);
    }

    private static HashSet<(int X, int Up, int Z)> GetCells(List<ShapeBlock> shape)
    {
        HashSet<(int X, int Up, int Z)> cells = new HashSet<(int X, int Up, int Z)>();
        foreach (ShapeBlock block in shape)
        {
            foreach (CellBox box in block.Boxes)
            {
                for (int x = box.X1 / 4; x < box.X2 / 4; x++)
                {
                    for (int up = box.Up1 / 4; up < box.Up2 / 4; up++)
                    {
                        for (int z = box.Z1 / 4; z < box.Z2 / 4; z++)
                        {
                            Check(cells.Add((block.X * 4 + x, block.Y * 4 + up, block.Z * 4 + z)), "boxes must not overlap");
                        }
                    }
                }
            }
        }

        return cells;
    }

    private static bool IsOnePiece(HashSet<(int X, int Up, int Z)> cells)
    {
        (int X, int Up, int Z) start = cells.First();
        HashSet<(int X, int Up, int Z)> reached = new HashSet<(int X, int Up, int Z)> { start };
        Queue<(int X, int Up, int Z)> open = new Queue<(int X, int Up, int Z)>(reached);
        while (open.TryDequeue(out (int X, int Up, int Z) cell))
        {
            foreach ((int x, int up, int z) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
            {
                (int X, int Up, int Z) next = (cell.X + x, cell.Up + up, cell.Z + z);
                if (cells.Contains(next) && reached.Add(next))
                {
                    open.Enqueue(next);
                }
            }
        }

        return reached.Count == cells.Count;
    }
}
