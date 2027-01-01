using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>The size of a den. All lengths are in blocks.</summary>
/// <param name="HalfMouth">Half of the width of the opening.</param>
/// <param name="MouthHeight">Height of the opening in its middle.</param>
/// <param name="RoomRadius">Radius of the hollow.</param>
/// <param name="RoomHeight">Height of the hollow in its middle.</param>
/// <param name="Rocks">How many boulders lie at the opening, from 0 to 3. The first one lies on its roof.</param>
/// <param name="OneInChunks">One in this many chunks of forest looks for a place for it.</param>
public sealed record DenKind(
    string Name,
    double HalfMouth,
    double MouthHeight,
    double RoomRadius,
    double RoomHeight,
    int Rocks,
    int OneInChunks)
{
    public static readonly DenKind Burrow = new DenKind("burrow", 0.6, 1.05, 1.15, 1.0, 0, 12);
    public static readonly DenKind Wolf = new DenKind("wolf den", 0.95, 1.6, 1.75, 1.9, 2, 80);
    public static readonly DenKind Bear = new DenKind("bear den", 1.3, 2.6, 2.8, 3.0, 3, 350);

    /// <summary>The rarest first. If a chunk is chosen for two of them, it gets the rarer one.</summary>
    public static readonly DenKind[] All = { Bear, Wolf, Burrow };

    /// <summary>Distance from the middle to the opening, where the roof ends.</summary>
    public double Front => RoomRadius + 1.2;

    /// <summary>The floor lies at least this many blocks below the ground above the hollow.</summary>
    public int Depth => (int)Math.Ceiling(RoomHeight + 0.75);

    /// <summary>The den changes nothing beyond this distance from its middle.</summary>
    public int Reach => (int)Math.Ceiling(Front + DenShape.LevelBeforeRamp + Depth / DenShape.RampSlope + DenShape.SpillLength);
}

/// <summary>One block that the den changes.</summary>
/// <param name="X">Position east of the middle of the hollow.</param>
/// <param name="Up">Height above the floor. 0 is the first block that stands on it.</param>
/// <param name="Z">Position south of the middle of the hollow.</param>
/// <param name="Boxes">What is left of the block. No box means air.</param>
public sealed record DenBlock(int X, int Up, int Z, List<CellBox> Boxes);

/// <summary>
/// The shape of an animal den: a round hole and a lopsided hollow below the natural ground, and nothing piled
/// up above it. In a slope, the opening goes straight into the hill. On level ground, a short trench slopes
/// down to it. An animal lives here, so nothing is even: roots hang into the opening, scratched-out earth lies
/// before it, and dry grass is heaped to one side of the hollow.
/// Everything is made of coarse cells, see CellGrid. A player can walk out of the trench.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public sealed class DenShape
{
    public const byte Earth = 1;
    public const byte Rock = 2;
    public const byte Bedding = 3;
    public const byte Root = 4;

    /// <summary>The floor before the opening is level for this length. Then the trench rises.</summary>
    public const double LevelBeforeRamp = 0.5;

    /// <summary>Blocks up for each block along the trench. A player walks up steps of half a block.</summary>
    public const double RampSlope = 0.85;

    /// <summary>Smallest length of the dug earth behind the end of the trench.</summary>
    public const double SpillLength = 1.6;

    // Blocks in the grid above the floor. One more layer below the floor holds everything together.
    private const int GridHeight = 9;
    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    // The roof is at least this many cells thick.
    private const int ThinnestRoof = 2;

    // A block with fewer cells is only a crumb, and is left out.
    private const int FewestCells = 4;

    // Roots and dry grass keep the way free for the animal: this part of the height of the opening, this far to
    // both sides of its middle.
    private const double FreeHeight = 0.74;
    private const double HalfWay = 0.5;

    private readonly DenKind kind;
    private readonly double angle;
    private readonly int[,] natural;
    private readonly Func<float> nextRandom;
    private readonly CellGrid grid;
    private readonly double[] phases = new double[8];

    // The hollow is wider on this side: 1 or -1.
    private readonly double nestSide;

    // 0 for a burrow, 1 for a wolf den, and more for a bear den. Larger animals leave more of a mess.
    private readonly double size;

    // Where the bottom of the trench reaches the ground, counted from the middle of the hollow.
    private double trenchEnd;

    /// <summary>New height of the ground in each column, counted from the floor. 0 is level with it.</summary>
    public int[,] Surface { get; }

    public List<DenBlock> Blocks { get; } = new List<DenBlock>();

    /// <summary>True if there is a second hole beside the den that fell in.</summary>
    public bool HasFallenHole { get; private set; }

    private DenShape(DenKind kind, double angle, int[,] natural, Func<float> nextRandom)
    {
        this.kind = kind;
        this.angle = angle;
        this.natural = natural;
        this.nextRandom = nextRandom;
        int side = 2 * kind.Reach + 1;
        grid = new CellGrid(side, GridHeight + 1, side);
        Surface = (int[,])natural.Clone();
        size = (kind.HalfMouth - DenKind.Burrow.HalfMouth) / (DenKind.Wolf.HalfMouth - DenKind.Burrow.HalfMouth);
        nestSide = nextRandom() < 0.5f ? -1 : 1;
        for (int number = 0; number < phases.Length; number++)
        {
            phases[number] = nextRandom() * 2 * Math.PI;
        }
    }

    /// <summary>Digs a den.</summary>
    /// <param name="angle">The direction in which the opening looks, seen from above.</param>
    /// <param name="natural">Height of the ground in each column, counted from the floor. The middle of
    /// the array is the middle of the hollow, and its side is twice the reach plus 1.</param>
    /// <returns>Null if the hollow would have a hole in its roof, or if the trench does not reach the surface.</returns>
    public static DenShape? Create(DenKind kind, double angle, int[,] natural, Func<float> nextRandom)
    {
        DenShape den = new DenShape(kind, angle, natural, nextRandom);
        if (!den.FindTrenchEnd())
        {
            return null;
        }

        den.FillGround();
        den.DigFallenHole();
        den.PlaceRocks();
        den.SpillEarth();
        den.Dig();
        if (!den.HasRoof())
        {
            return null;
        }

        den.HeapBedding();
        den.HangRoots();
        den.RemoveCrumbs();
        den.grid.RemoveLooseCells(kind.Reach * CellsPerBlock, 0, kind.Reach * CellsPerBlock);
        den.CollectBlocks();
        return den;
    }

    /// <summary>Distance from the middle towards the opening, and sideways from that line.</summary>
    public static (double Along, double Across) Turn(double x, double z, double angle)
    {
        return (x * Math.Cos(angle) + z * Math.Sin(angle), z * Math.Cos(angle) - x * Math.Sin(angle));
    }

    /// <summary>True for the columns of the hollow, without the way in.</summary>
    public bool IsRoom(int x, int z)
    {
        return x * x + z * z < kind.RoomRadius * kind.RoomRadius;
    }

    /// <summary>True for the columns of the hollow where the dry grass is heaped up.</summary>
    public bool HasBedding(int x, int z)
    {
        (double along, double across) = Turn(x, z, angle);
        return IsRoom(x, z) && GetNestDistance(along, across) < 1;
    }

    /// <summary>True for the columns of the trench and before it, which are worn by paws.</summary>
    public bool IsBeforeMouth(int x, int z)
    {
        (double along, double across) = Turn(x, z, angle);
        double halfWidth = kind.HalfMouth + 0.5 + 0.3 * (along - kind.Front) + 0.3 * Math.Sin(1.9 * along + phases[6] + across);
        return along > kind.Front && along <= trenchEnd + SpillLength + 0.5 && Math.Abs(across) <= halfWidth;
    }

    // ------------------------------------------------------------------ Shape

    private double Between(double smallest, double largest)
    {
        return smallest + nextRandom() * (largest - smallest);
    }

    /// <summary>Height of the ground in the direction of the opening.</summary>
    private int GetGroundBefore(double along)
    {
        return natural[
            kind.Reach + (int)Math.Round(along * Math.Cos(angle)),
            kind.Reach + (int)Math.Round(along * Math.Sin(angle))];
    }

    /// <summary>Height of the bottom of the trench.</summary>
    private double GetRamp(double along)
    {
        return Math.Max(0, (along - kind.Front - LevelBeforeRamp) * RampSlope);
    }

    private bool FindTrenchEnd()
    {
        for (trenchEnd = kind.Front; trenchEnd <= kind.Reach - SpillLength + 0.5; trenchEnd += 0.25)
        {
            if (GetRamp(trenchEnd) >= GetGroundBefore(trenchEnd))
            {
                return true;
            }
        }

        return false;
    }

    private void FillGround()
    {
        for (int cellX = 0; cellX < grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < grid.SizeZ; cellZ++)
            {
                int layers = 1 + Math.Min(GridHeight, natural[cellX / CellsPerBlock, cellZ / CellsPerBlock]);
                for (int cellUp = 0; cellUp < layers * CellsPerBlock; cellUp++)
                {
                    grid.Set(cellX, cellUp, cellZ, Earth);
                }
            }
        }
    }

    /// <summary>One cell above the floor, with the position of its middle.</summary>
    /// <param name="Ground">Height of the natural ground in its column.</param>
    private readonly record struct Cell(int CellX, int CellUp, int CellZ, double X, double Up, double Z, double Along, double Across, int Ground);

    private void ForEachCell(Action<Cell> action)
    {
        for (int cellX = 0; cellX < grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < grid.SizeZ; cellZ++)
            {
                double x = (cellX + 0.5) / CellsPerBlock - kind.Reach - 0.5;
                double z = (cellZ + 0.5) / CellsPerBlock - kind.Reach - 0.5;
                (double along, double across) = Turn(x, z, angle);
                int ground = natural[cellX / CellsPerBlock, cellZ / CellsPerBlock];
                for (int cellUp = CellsPerBlock; cellUp < grid.SizeUp; cellUp++)
                {
                    action(new Cell(cellX, cellUp, cellZ, x, (cellUp + 0.5) / CellsPerBlock - 1, z, along, across, ground));
                }
            }
        }
    }

    private void Set(Cell cell, byte material)
    {
        grid.Set(cell.CellX, cell.CellUp, cell.CellZ, material);
    }

    private byte Get(Cell cell)
    {
        return grid.Get(cell.CellX, cell.CellUp, cell.CellZ);
    }

    /// <summary>One boulder on the roof of the opening, half in the ground, and others pushed to its sides.</summary>
    private void PlaceRocks()
    {
        for (int number = 0; number < kind.Rocks; number++)
        {
            bool isOnRoof = number == 0;
            double side = number == 1 ? nestSide : -nestSide;
            double radius = kind.HalfMouth * (isOnRoof ? Between(0.85, 1.15) : Between(0.5, 0.85));
            double along = isOnRoof ? kind.Front - 0.55 * radius : kind.Front + Between(0, 1.4);
            double across = isOnRoof ? Between(-0.5, 0.5) : side * (kind.HalfMouth + 0.3 + 0.8 * radius);
            double ground = GetGroundBefore(along);
            double middleUp = isOnRoof ? Math.Max(ground, kind.MouthHeight + 0.6 * radius) : ground + 0.1;
            double middleX = along * Math.Cos(angle) - across * Math.Sin(angle);
            double middleZ = along * Math.Sin(angle) + across * Math.Cos(angle);

            // Longer than wide, a little lower than that, and tilted.
            double turn = nextRandom() * Math.PI;
            double tilt = Between(-0.4, 0.4);
            double breadth = Between(0.7, 0.9);
            ForEachCell(cell =>
            {
                if (Math.Abs(cell.X - middleX) > 1.5 * radius || Math.Abs(cell.Z - middleZ) > 1.5 * radius)
                {
                    return;
                }

                (double length, double sideways) = Turn(cell.X - middleX, cell.Z - middleZ, turn);
                double up = (cell.Up - middleUp - tilt * length) / (0.7 * radius);
                double distance = Math.Pow(Math.Abs(length) / radius, 3.5) + Math.Pow(Math.Abs(sideways) / (breadth * radius), 3.5) + Math.Pow(Math.Abs(up), 3.5);
                if (distance < 1)
                {
                    Set(cell, Rock);
                }
            });
        }
    }

    /// <summary>Another try beside the den: a shallow hole that fell in.</summary>
    private void DigFallenHole()
    {
        if (nextRandom() > 0.25 + 0.1 * size)
        {
            return;
        }

        double radius = 0.65 + 0.22 * size;
        double depth = 0.6 + 0.35 * size;
        double middleAlong = kind.Front + Between(-0.6, 0.6);
        double middleAcross = -nestSide * (kind.HalfMouth + 0.9 + 1.3 * radius);
        double distance = Math.Sqrt(middleAlong * middleAlong + middleAcross * middleAcross);
        if (distance + 1.3 * radius > kind.Reach || distance - 1.3 * radius < 1.2 * kind.RoomRadius)
        {
            return;
        }

        HasFallenHole = true;
        ForEachCell(cell =>
        {
            double along = (cell.Along - middleAlong) / (1.2 * radius);
            double across = (cell.Across - middleAcross) / radius;
            if (Math.Abs(along) > 1.2 || Math.Abs(across) > 1.2)
            {
                return;
            }

            double wobble = 1 + 0.18 * Math.Sin(3 * Math.Atan2(across, along) + phases[7]);
            double flat = (along * along + across * across) / (wobble * wobble);

            // Deeper on the side of the hill, where the animal dug on.
            double bottom = cell.Ground - depth * (1 - flat * flat) * (1 - 0.4 * along);
            if (flat < 1 && cell.Up > bottom)
            {
                Set(cell, CellGrid.Empty);
            }
        });
    }

    /// <summary>
    /// Loose earth that the animal threw out behind it. It spreads like a fan from the end of the trench, in
    /// ragged tongues, and most of it lies beside the way. It is at most half a block high.
    /// </summary>
    private void SpillEarth()
    {
        double length = Math.Min(1.7 + 0.8 * size, kind.Reach + 0.3 - trenchEnd);
        double drift = nestSide * Between(0.1, 0.4);
        double start = trenchEnd - 0.4;
        ForEachCell(cell =>
        {
            double along = cell.Along - start;
            if (cell.Up < cell.Ground || cell.Up > cell.Ground + 0.5 || along < 0 || cell.Along < kind.Front + 0.3)
            {
                return;
            }

            double across = cell.Across - drift * along;
            double halfWidth = kind.HalfMouth + 0.4 + 0.5 * along;
            double tongues = 1 + 0.35 * Math.Sin(6 * Math.Atan2(across, along + 0.6) + phases[5]) + 0.15 * Math.Sin(4.3 * along + 3.1 * across);
            double distance = (Math.Pow(along / (length + 0.4), 2) + Math.Pow(across / halfWidth, 2)) * tongues;
            double height = 0.62 * (1 - distance);
            bool isWay = Math.Abs(cell.Across) < HalfWay;
            if (cell.Up - cell.Ground < (isWay ? Math.Min(height, 0.25) : height))
            {
                Set(cell, Earth);
            }
        });
    }

    private void Dig()
    {
        ForEachCell(cell =>
        {
            if (Get(cell) == CellGrid.Empty)
            {
                return;
            }

            bool isInHollow = IsInHollow(cell.Along, cell.Across, cell.Up) && cell.Up > GetFloor(cell);
            if (isInHollow || IsInTrench(cell.Along, cell.Across, cell.Up))
            {
                Set(cell, CellGrid.Empty);
            }
        });
    }

    /// <summary>Low humps on the floor of the hollow, but not on the way in and in the middle.</summary>
    private double GetFloor(Cell cell)
    {
        bool isHump = Math.Sin(2.2 * cell.X + phases[3]) * Math.Sin(2.5 * cell.Z + phases[4]) > 0.35;
        return isHump && !IsKeptFree(cell) ? 0.25 : 0;
    }

    private static bool IsKeptFree(Cell cell)
    {
        bool isMiddleBlock = Math.Abs(cell.X) < 0.5 && Math.Abs(cell.Z) < 0.5;
        return isMiddleBlock || (cell.Along > -0.3 && Math.Abs(cell.Across) < HalfWay);
    }

    /// <summary>The roof ends in an uneven line, not in a straight wall.</summary>
    private double GetFront(double across, double up)
    {
        return kind.Front + 0.16 * Math.Sin(3.4 * across + phases[2]) - 0.12 * Math.Sin(2.6 * up + phases[1]);
    }

    private bool IsInHollow(double along, double across, double up)
    {
        // A dome whose widest place lies a little above the floor.
        bool IsInDome(double middleAlong, double middleAcross, double radius, double height)
        {
            double wobble = 1
                + 0.08 * Math.Sin(2.3 * along + phases[0])
                + 0.07 * Math.Sin(2.9 * across + phases[1])
                + 0.04 * Math.Sin(3.3 * up + phases[2]);
            double flat = (Math.Pow(along - middleAlong, 2) + Math.Pow(across - middleAcross, 2)) / Math.Pow(radius * wobble, 2);
            double middleUp = 0.22 * height;
            return flat + Math.Pow((up - middleUp) / (height - middleUp), 2) < 1;
        }

        double room = kind.RoomRadius;
        if (up > 1.1 * kind.RoomHeight || Math.Abs(across) > 1.5 * room || along < -1.5 * room || along > kind.Front + 0.5)
        {
            return false;
        }

        return IsInDome(0, -0.08 * nestSide * room, 0.94 * room, kind.RoomHeight)
            || IsInDome(-0.25 * room, 0.45 * nestSide * room, 0.62 * room, 0.75 * kind.RoomHeight)
            || (along > 0 && along <= GetFront(across, up) && IsInMouth(along, across, up));
    }

    /// <summary>A round hole. The ground cuts off its lowest part.</summary>
    private bool IsInMouth(double along, double across, double up)
    {
        double middleUp = 0.38 * kind.MouthHeight;
        double sideways = (across - 0.08 * Math.Sin(1.6 * along + phases[3])) / (1.12 * kind.HalfMouth);
        double upwards = (up - middleUp) / (kind.MouthHeight - middleUp);
        double turned = Math.Atan2(upwards, sideways);
        double wobble = 1 + 0.07 * Math.Sin(3 * turned + phases[4]) + 0.05 * Math.Sin(5 * turned + phases[5]);
        return sideways * sideways + upwards * upwards < wobble * wobble;
    }

    private bool IsInTrench(double along, double across, double up)
    {
        // Wider at the top and at its end, with ragged sides and a hollow bottom, or it would look like a ditch
        // dug with a spade.
        double halfWidth = kind.HalfMouth * 1.05
            + 0.16 * up
            + 0.14 * Math.Max(0, along - kind.Front)
            + 0.12 * Math.Sin(1.7 * along + phases[2])
            + 0.1 * Math.Sin(3.9 * along + 2 * up + Math.Sign(across) + phases[6]);
        double part = Math.Abs(across) / halfWidth;
        return along > GetFront(across, up) && along < trenchEnd + 0.25 && part < 1 && up > GetRamp(along) + 0.4 * Math.Pow(part, 5);
    }

    /// <summary>True if there is enough earth or rock above every part of the hollow and the start of the way in.</summary>
    private bool HasRoof()
    {
        for (int cellX = 0; cellX < grid.SizeX; cellX++)
        {
            for (int cellZ = 0; cellZ < grid.SizeZ; cellZ++)
            {
                double x = (cellX + 0.5) / CellsPerBlock - kind.Reach - 0.5;
                double z = (cellZ + 0.5) / CellsPerBlock - kind.Reach - 0.5;
                (double along, double across) = Turn(x, z, angle);
                if (along >= kind.RoomRadius + 0.3 || !IsInHollow(along, across, 0.375))
                {
                    continue;
                }

                int roof = 0;
                for (int cellUp = 2 * CellsPerBlock; cellUp < grid.SizeUp; cellUp++)
                {
                    roof += grid.Get(cellX, cellUp, cellZ) != CellGrid.Empty ? 1 : 0;
                }

                if (roof < ThinnestRoof)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // ------------------------------------------------------------------ What the animal brought in

    /// <summary>Distance from the middle of the nest, where 1 is its edge.</summary>
    private double GetNestDistance(double along, double across)
    {
        double room = kind.RoomRadius;
        return Math.Sqrt(Math.Pow(along + 0.35 * room, 2) + Math.Pow(across - 0.5 * nestSide * room, 2)) / (0.8 * room);
    }

    /// <summary>Dry grass, heaped to the wide side of the hollow, with a dent where the animal lies.</summary>
    private void HeapBedding()
    {
        double highest = 0.3 + 0.3 * kind.RoomHeight * 0.75;
        ForEachCell(cell =>
        {
            if (cell.Up > highest + 0.2 || Get(cell) != CellGrid.Empty)
            {
                return;
            }

            double distance = GetNestDistance(cell.Along, cell.Across);
            double ragged = 0.1 * Math.Sin(5.3 * cell.X + phases[6]) * Math.Sin(4.7 * cell.Z + phases[7]);
            double height = highest * (1 - Math.Pow(distance, 3)) * (0.55 + 0.6 * Math.Min(1, distance)) + ragged;
            if (distance < 1 && cell.Up < height && !IsKeptFree(cell) && IsInHollow(cell.Along, cell.Across, cell.Up))
            {
                Set(cell, Bedding);
            }
        });
    }

    /// <summary>Thin roots that hang from the roof, most of them in the opening.</summary>
    private void HangRoots()
    {
        int count = 5 + (int)(5 * size + 3 * nextRandom());
        for (int number = 0; number < count; number++)
        {
            bool isInRoom = number % 4 == 3;
            double along = isInRoom ? Between(-0.7, 0.5) * kind.RoomRadius : kind.Front - Between(0.2, 0.7);
            double across = Between(-0.95, 0.95) * (isInRoom ? 0.7 * kind.RoomRadius : kind.HalfMouth);
            double lowest = Math.Abs(across) < HalfWay + 0.15 ? FreeHeight * kind.MouthHeight : 0.35 * kind.MouthHeight;
            int cellX = (int)Math.Floor((along * Math.Cos(angle) - across * Math.Sin(angle) + kind.Reach + 0.5) * CellsPerBlock);
            int cellZ = (int)Math.Floor((along * Math.Sin(angle) + across * Math.Cos(angle) + kind.Reach + 0.5) * CellsPerBlock);

            // Go up from the middle of the opening to its roof.
            int cellUp = (int)Math.Round((1 + 0.45 * kind.MouthHeight) * CellsPerBlock);
            while (cellUp < grid.SizeUp && grid.Get(cellX, cellUp, cellZ) == CellGrid.Empty)
            {
                cellUp++;
            }

            // Without a roof there is nothing to hang from.
            int length = 2 + (int)(nextRandom() * (2.5 + 2 * size));
            bool hangsOnEarth = cellUp < grid.SizeUp && grid.Get(cellX, cellUp, cellZ) == Earth;
            for (int part = 0; part <= length && hangsOnEarth; part++, cellUp--)
            {
                bool isTooLow = (cellUp + 0.0) / CellsPerBlock - 1 < lowest;
                bool isFree = part == 0 || grid.Get(cellX, cellUp, cellZ) == CellGrid.Empty;
                if (isTooLow || !isFree)
                {
                    break;
                }

                grid.Set(cellX, cellUp, cellZ, Root);

                // Now and then it goes on beside itself, so that it is not straight. Then it could be above the
                // way, so it must end higher.
                double lowestBeside = FreeHeight * kind.MouthHeight;
                bool isAboveWay = (cellUp + 0.0) / CellsPerBlock - 1 >= lowestBeside;
                if (part > 0 && isAboveWay && nextRandom() < 0.4f && grid.Get(cellX + 1, cellUp, cellZ) == CellGrid.Empty)
                {
                    cellX++;
                    lowest = lowestBeside;
                    grid.Set(cellX, cellUp, cellZ, Root);
                }
            }
        }
    }

    // ------------------------------------------------------------------ From cells to blocks

    private void RemoveCrumbs()
    {
        int side = Surface.GetLength(0);
        for (int indexX = 0; indexX < side; indexX++)
        {
            for (int indexZ = 0; indexZ < side; indexZ++)
            {
                for (int up = 0; up < GridHeight; up++)
                {
                    if (grid.CountCells(indexX, up + 1, indexZ) < FewestCells)
                    {
                        grid.ClearBlock(indexX, up + 1, indexZ);
                    }
                }
            }
        }
    }

    private void CollectBlocks()
    {
        int side = Surface.GetLength(0);
        for (int indexX = 0; indexX < side; indexX++)
        {
            for (int indexZ = 0; indexZ < side; indexZ++)
            {
                int ground = natural[indexX, indexZ];
                int top = Math.Min(ground, 0);
                for (int up = 0; up < GridHeight; up++)
                {
                    int cells = grid.CountCells(indexX, up + 1, indexZ);
                    top = cells > 0 ? up + 1 : top;
                    bool wasEarth = up < ground;
                    if (cells == 0 && !wasEarth)
                    {
                        continue;
                    }

                    List<CellBox> boxes = grid.FindBoxes(indexX, up + 1, indexZ);
                    bool isPlainEarth = cells == CellGrid.CellsInFullBlock && boxes.TrueForAll(box => box.Material == Earth);
                    if (!isPlainEarth || !wasEarth)
                    {
                        Blocks.Add(new DenBlock(indexX - kind.Reach, up, indexZ - kind.Reach, boxes));
                    }
                }

                // The top of a high slope is above the grid, and stays.
                Surface[indexX, indexZ] = ground > GridHeight ? ground : top;
            }
        }
    }
}
