using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// The rotted floor inside of a hollow trunk: ridges of wood along the grain, heaps of crumbs, splinters, knots
/// and bare earth between them. It never gets so high or steep that a player can't walk over it.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public static class HollowTrunkFloor
{
    /// <summary>Wood that has crumbled to brown earth. The other materials are those of WoodShape.</summary>
    public const byte Crumbs = 7;

    // A player always finds a way along the middle. There, nothing is higher than half a block above the ground.
    private const double PathHalfWidth = 0.9;
    private const int HighestCellsOnPath = 2;
    private const double DipRadius = 1.3;

    private readonly record struct Heap(double Along, double Across, double Radius, double Height, bool IsKnot);

    /// <summary>Lowers the ground by one block in one or two places, where it is level.</summary>
    public static void DigDips(Dictionary<(int X, int Z), int> floors, HollowTrunk trunk, Func<float> nextRandom)
    {
        if (trunk.Size != TrunkSize.Giant)
        {
            return;
        }

        for (int number = 0; number < 2; number++)
        {
            double middle = WoodShape.GetBetween(nextRandom, -0.7, 0.7) * trunk.Length / 2;
            double side = WoodShape.GetBetween(nextRandom, -0.7, 0.7);
            List<(int X, int Z)> dip = new List<(int X, int Z)>();
            int lowest = int.MaxValue;
            int highest = int.MinValue;
            foreach (((int x, int z), int floor) in floors)
            {
                (double along, double across) = trunk.GetPlace(x + 0.5, z + 0.5);
                double distance = Math.Sqrt((along - middle) * (along - middle) + (across - side) * (across - side));
                if (distance < DipRadius + 2)
                {
                    lowest = Math.Min(lowest, floor);
                    highest = Math.Max(highest, floor);
                }

                if (distance < DipRadius)
                {
                    dip.Add((x, z));
                }
            }

            if (lowest == highest)
            {
                dip.ForEach(column => floors[column]--);
            }
        }
    }

    /// <summary>Builds the floor on the ground of the trunk.</summary>
    /// <param name="lowest">The height of the lowest layer of the sculpture.</param>
    public static void Add(Sculpture wood, HollowTrunk trunk, int lowest, Func<double, double> getLine, Func<int, int, int> getGround, Func<float> nextRandom)
    {
        const int cells = CellGrid.CellsPerBlock;
        double Between(double smallest, double largest) => WoodShape.GetBetween(nextRandom, smallest, largest);
        TrunkSize size = trunk.Size;
        double half = trunk.Length / 2;
        double scale = Math.Min(1, size.InnerRadius / 2.2);
        double[] phases = { Between(0, 6.28), Between(0, 6.28), Between(0, 6.28), Between(0, 6.28) };
        List<Heap> heaps = new List<Heap>();
        for (int number = 0; number < trunk.Length / 2.6; number++)
        {
            // Most of what fell from the walls lies at the sides.
            double across = (number % 2 == 0 ? 1 : -1) * Between(0.2, 0.85) * size.InnerRadius;
            bool isKnot = number % 5 == 4;
            heaps.Add(new Heap(Between(-half, half), across, (isKnot ? Between(0.35, 0.6) : Between(0.8, 1.9)) * scale, Between(0.6, 1.5) * scale, isKnot));
        }

        int[,] tops = new int[wood.Grid.SizeX, wood.Grid.SizeZ];
        int[,] grounds = new int[wood.Grid.SizeX, wood.Grid.SizeZ];
        byte[,] materials = new byte[wood.Grid.SizeX, wood.Grid.SizeZ];
        List<(int X, int Z)> path = new List<(int X, int Z)>();
        for (int cellX = 0; cellX < wood.Grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < wood.Grid.SizeZ; cellZ++)
            {
                (double worldX, _, double worldZ) = wood.GetPosition(cellX, 0, cellZ);
                (double along, double across) = trunk.GetPlace(worldX, worldZ);
                double toEnd = half - Math.Abs(along);
                int ground = (getGround((int)Math.Floor(worldX), (int)Math.Floor(worldZ)) + 1 - lowest) * cells;
                grounds[cellX, cellZ] = ground;
                tops[cellX, cellZ] = ground;
                if (toEnd < 0.4 || Math.Abs(across) > size.InnerRadius)
                {
                    continue;
                }

                // Three to seven ridges along the grain. They sway a little, and each one ends and starts again.
                double wave = Math.Cos(across * 5.2 + 0.5 * Math.Sin(0.35 * along + phases[0]) + phases[1]);
                double strength = 0.55 + 0.55 * Math.Sin(0.7 * along + 1.9 * Math.Round(across * 0.83) + phases[2]);
                double ridge = 0.62 * Math.Max(0, wave) * strength;
                double hollow = 0.45 * Math.Sin(0.9 * along + phases[3]) * Math.Cos(1.3 * across + phases[0]);
                double height = 0.08 + scale * (ridge + hollow) + 0.3 * Math.Pow(across / size.InnerRadius, 2);
                byte material = ridge > 0.2 ? WoodShape.Inside : WoodShape.Rotten;
                foreach (Heap heap in heaps)
                {
                    double x = (along - heap.Along) / (heap.IsKnot ? 1 : 1.4);
                    double share = 1 - (x * x + (across - heap.Across) * (across - heap.Across)) / (heap.Radius * heap.Radius);
                    if (share <= 0 || share * heap.Height < height)
                    {
                        continue;
                    }

                    // The crumbs lie loose, so their surface is a bit rough.
                    height = share * heap.Height + (heap.IsKnot ? 0 : 0.12 * Math.Sin(9 * along + 7 * across));
                    material = heap.IsKnot ? WoodShape.Inside : Math.Sin(3.1 * along + phases[1]) + Math.Sin(2.7 * across + phases[2]) > -0.4 ? Crumbs : WoodShape.Rotten;
                }

                // The ground has whole steps, and the floor goes over them in a gentle slope.
                double top = getLine(along) + 1.1 + height * Math.Min(1, toEnd / 2) - lowest;
                tops[cellX, cellZ] = Math.Max(ground, (int)Math.Round(top * cells));
                materials[cellX, cellZ] = material;
                if (Math.Abs(across) < PathHalfWidth)
                {
                    path.Add((cellX, cellZ));
                    tops[cellX, cellZ] = Math.Min(tops[cellX, cellZ], ground + HighestCellsOnPath);
                }
            }
        }

        RemoveThinPieces(wood, tops, grounds);
        LimitSteps(path, tops, grounds);
        for (int cellX = 0; cellX < wood.Grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < wood.Grid.SizeZ; cellZ++)
            {
                for (int up = grounds[cellX, cellZ]; up < tops[cellX, cellZ]; up++)
                {
                    if (wood.Grid.Get(cellX, up, cellZ) == CellGrid.Empty)
                    {
                        wood.Grid.Set(cellX, up, cellZ, materials[cellX, cellZ]);
                    }
                }
            }
        }

        AddSplinters(wood, trunk, getLine, nextRandom);
    }

    /// <summary>Blocks with very little wood stay bare ground. The clean-up would change their shape, and plants need room.</summary>
    private static void RemoveThinPieces(Sculpture wood, int[,] tops, int[,] grounds)
    {
        const int cells = CellGrid.CellsPerBlock;
        for (int blockX = 0; blockX < wood.Grid.SizeX; blockX += cells)
        {
            for (int blockZ = 0; blockZ < wood.Grid.SizeZ; blockZ += cells)
            {
                // From the second block above the ground downwards.
                for (int layer = cells; layer >= 0; layer -= cells)
                {
                    int filled = 0;
                    for (int number = 0; number < cells * cells; number++)
                    {
                        int height = tops[blockX + number % cells, blockZ + number / cells] - grounds[blockX + number % cells, blockZ + number / cells];
                        filled += Math.Clamp(height - layer, 0, cells);
                    }

                    for (int number = 0; number < cells * cells && filled < CellGrid.FewestCellsInBlock; number++)
                    {
                        ref int top = ref tops[blockX + number % cells, blockZ + number / cells];
                        top = Math.Min(top, grounds[blockX + number % cells, blockZ + number / cells] + layer);
                    }
                }
            }
        }
    }

    /// <summary>Lowers the path until the only steps higher than half a block are those of the ground itself.</summary>
    private static void LimitSteps(List<(int X, int Z)> path, int[,] tops, int[,] grounds)
    {
        bool hasChanged = true;
        while (hasChanged)
        {
            hasChanged = false;
            foreach ((int x, int z) in path)
            {
                int lowest = Math.Min(Math.Min(tops[x - 1, z], tops[x + 1, z]), Math.Min(tops[x, z - 1], tops[x, z + 1]));
                int highest = Math.Max(grounds[x, z], lowest + HighestCellsOnPath);
                if (tops[x, z] > highest)
                {
                    tops[x, z] = highest;
                    hasChanged = true;
                }
            }
        }
    }

    /// <summary>Broken spikes of wood that still stand beside the path.</summary>
    private static void AddSplinters(Sculpture wood, HollowTrunk trunk, Func<double, double> getLine, Func<float> nextRandom)
    {
        if (trunk.Size != TrunkSize.Giant)
        {
            return;
        }

        for (int number = 0; number < trunk.Length / 3; number++)
        {
            double along = WoodShape.GetBetween(nextRandom, -0.45, 0.45) * trunk.Length;
            double across = (nextRandom() < 0.5 ? -1 : 1) * WoodShape.GetBetween(nextRandom, 1.45, 2.2);
            double height = WoodShape.GetBetween(nextRandom, 0.5, 1.3);
            double x = trunk.X + along * Math.Cos(trunk.Angle) - across * Math.Sin(trunk.Angle);
            double z = trunk.Z + along * Math.Sin(trunk.Angle) + across * Math.Cos(trunk.Angle);
            for (double up = 0; up < height + 1; up += 0.2)
            {
                wood.FillBall(x, getLine(along) + 1 + up, z, 0.36 * (1.2 - up / (height + 1)), WoodShape.Inside);
            }
        }
    }
}
