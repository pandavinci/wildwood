using System;
using System.Collections.Generic;
using System.Linq;
using Wildwood;

/// <summary>Checks the floor inside of the hollow trunks. That a player can walk through is checked in Program.cs.</summary>
internal static class TrunkChecks
{
    public static void Run()
    {
        int dips = 0;
        foreach (TrunkSize size in TrunkSize.All)
        {
            for (int seed = 0; seed < 8; seed++)
            {
                Random random = new Random(seed);
                double angle = random.NextDouble() * 2 * Math.PI;
                double slope = 0.08 * random.NextDouble();
                int GetGround(int x, int z) => 100 + (int)Math.Round(slope * x);
                HollowTrunk? trunk = HollowTrunk.TryPlan(size, 0.5, 0.5, angle, size.ShortestLength, (x, z) => GetGround(x, z), () => (float)random.NextDouble());
                Check(trunk != null, "a trunk must fit on nearly level ground");
                dips += CheckFloor(trunk!, $"{size.Name} {seed}");
            }
        }

        Check(dips > 0, "some giant trunks must have a dip in the ground");
    }

    /// <returns>The number of columns that lie deeper than the line below the trunk.</returns>
    private static int CheckFloor(HollowTrunk trunk, string name)
    {
        Dictionary<(int X, int Z), int> tops = new Dictionary<(int X, int Z), int>();
        bool hasCrumbs = false;
        foreach (ShapeBlock block in trunk.Wood)
        {
            foreach (CellBox box in block.Boxes)
            {
                hasCrumbs |= box.Material == HollowTrunkFloor.Crumbs;
                for (int number = 0; number < 16; number++)
                {
                    (int x, int z) cell = (block.X * 4 + number % 4, block.Z * 4 + number / 4);
                    bool isInBox = number % 4 * 4 >= box.X1 && number % 4 * 4 < box.X2 && number / 4 * 4 >= box.Z1 && number / 4 * 4 < box.Z2;
                    int top = block.Y * 4 + box.Up2 / 4;

                    // Everything higher belongs to the roof.
                    if (isInBox && trunk.Floors.TryGetValue((block.X, block.Z), out int floor) && top <= (floor + 1) * 4 + 6)
                    {
                        tops[cell] = Math.Max(top, tops.GetValueOrDefault(cell));
                    }
                }
            }
        }

        // The floor along the line in the middle of the trunk, in quarters of a block.
        int bare = 0;
        int changes = 0;
        int steps = 0;
        int? before = null;
        for (double along = -trunk.Length / 2 + 1; along < trunk.Length / 2 - 1; along += 0.25)
        {
            int cellX = (int)Math.Floor((trunk.X + along * Math.Cos(trunk.Angle)) * 4);
            int cellZ = (int)Math.Floor((trunk.Z + along * Math.Sin(trunk.Angle)) * 4);
            int ground = (trunk.Floors[(cellX >> 2, cellZ >> 2)] + 1) * 4;
            int top = Math.Max(ground, tops.GetValueOrDefault((cellX, cellZ)));
            Check(top <= ground + 2, $"{name}: nothing on the path may be higher than half a block");
            Check(before == null || Math.Abs(top - before.Value) <= 4, $"{name}: a step on the path is higher than a block");
            bare += top == ground ? 1 : 0;
            changes += before != null && before != top ? 1 : 0;
            before = top;
            steps++;
        }

        Check(changes >= steps / 12, $"{name}: the floor is flat, with {changes} changes on {steps} steps");
        Check(bare < steps, $"{name}: there is no wood on the floor");
        Check(hasCrumbs, $"{name} has no crumbs");
        Check(trunk.Wood.All(block => block.Boxes.All(box => box.Material is >= WoodShape.Upright and <= HollowTrunkFloor.Crumbs)), $"{name} has an unknown material");
        return trunk.Floors.Count(column => column.Value < Math.Floor(trunk.Ground + trunk.Slope * trunk.GetPlace(column.Key.X + 0.5, column.Key.Z + 0.5).Along + 0.25));
    }

    private static void Check(bool isCorrect, string rule)
    {
        if (!isCorrect)
        {
            throw new Exception("Check failed: " + rule);
        }
    }
}
