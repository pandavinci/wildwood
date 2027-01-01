using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>One block of a giant stump.</summary>
/// <param name="X">Position east of the middle of the stump, in blocks.</param>
/// <param name="Up">Height above the ground. 0 is the first block that stands on it.</param>
/// <param name="Z">Position south of the middle of the stump, in blocks.</param>
/// <param name="Boxes">What the block is made of. A whole block has one box that fills it.</param>
public sealed record StumpBlock(int X, int Up, int Z, List<CellBox> Boxes)
{
    public bool IsFull => Boxes.Count == 1
        && Boxes[0] == new CellBox(0, 0, 0, 16, 16, 16, Boxes[0].Material);
}

/// <summary>A giant stump and the ground inside of it.</summary>
/// <param name="HollowColumns">The columns of the hollow, without the crack. Floor is the height of their
/// ground: 0 is the normal one, and -1 is a dip of one block.</param>
public sealed record StumpShape(List<StumpBlock> Blocks, List<(int X, int Z, int Floor)> HollowColumns);

/// <summary>
/// The shape of the dead trunk of a giant tree. The tree broke off long ago, and the trunk rotted from
/// the inside. What is left is an uneven shell with a splintered edge, open to the sky, with thick roots.
/// A crack in its side happens to be wide enough at the ground to walk in.
/// It is a coarse sculpture, see CellGrid. This file only does the math, so that it can be tested
/// without the game.
/// </summary>
public sealed class GiantStump
{
    /// <summary>The roots end at this distance from the middle, in both directions.</summary>
    public const int Reach = 13;

    /// <summary>The foot of the stump goes this many blocks below the floor, for uneven ground.</summary>
    public const int BuriedBlocks = 7;

    public const int LargestHeight = 20;

    /// <summary>A player always fits through the crack up to this height.</summary>
    public const double PassableHeight = 2.4;

    /// <summary>The wall of the trunk ends before this distance. Only roots go further.</summary>
    public const int TrunkRadius = 8;

    // The materials. The outside grain stands upright. On the roots it lies along the root, in one of
    // two directions.
    public const byte Outside = 1;
    public const byte Inside = 2;
    public const byte OutsideNorthSouth = 3;
    public const byte OutsideWestEast = 4;
    public const byte Rotten = 5;

    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    // Half of the width of the crack at the ground, in blocks.
    private const double SmallestHalfWidth = 0.95;

    // Roots keep this angle free on both sides of the crack.
    private const double FreeAngleAtCrack = 0.55;

    // Whole blocks up to this height are not split into outer and inner wood, which keeps them simple.
    private const int SimpleBlocksUpTo = 5;

    /// <summary>One root: its direction, its strength (about 1) and how far it reaches.</summary>
    private readonly record struct Root(double Angle, double Strength, double End);

    /// <summary>A thick place on the inner wall: an upright rib or a ledge.</summary>
    private readonly record struct Bump(double Angle, double Up, double HalfAngle, double HalfHeight, double Thickness);

    /// <summary>A narrow split that runs down from the broken edge.</summary>
    private readonly record struct Split(double Angle, double Length);

    private readonly CellGrid grid = new CellGrid(2 * Reach + 1, LargestHeight + BuriedBlocks, 2 * Reach + 1);
    private readonly Func<float> nextRandom;
    private readonly List<Root> roots = new List<Root>();
    private readonly List<Bump> bumps = new List<Bump>();
    private readonly List<Split> splits = new List<Split>();
    private readonly double[] phases = new double[16];
    private readonly double[] splinters = new double[26];
    private readonly double[,] fibres;
    private readonly double[,] crackJags = new double[2, LargestHeight * 2];
    private readonly double highSide;
    private readonly double highSideHeight;
    private readonly double crackAngle;
    private readonly double crackTop;
    private readonly double crackLean;

    private GiantStump(double crackAngle, Func<float> nextRandom)
    {
        this.nextRandom = nextRandom;
        this.crackAngle = crackAngle;
        FillWithRandom(phases, 0, 2 * Math.PI);
        FillWithRandom(splinters, -1, 1);

        // The wood breaks along its fibres, so small columns of it end at different heights.
        fibres = new double[grid.SizeX / 2, grid.SizeZ / 2];
        for (int x = 0; x < fibres.GetLength(0); x++)
        {
            for (int z = 0; z < fibres.GetLength(1); z++)
            {
                fibres[x, z] = GetRandomBetween(0, 1.5);
            }
        }

        for (int row = 0; row < crackJags.GetLength(1); row++)
        {
            crackJags[0, row] = GetRandomBetween(-0.1, 0.35);
            crackJags[1, row] = GetRandomBetween(-0.1, 0.35);
        }

        // The high side is near the crack, but not above it. So the crack ends inside of the wall, or
        // it runs into a low part of the broken edge.
        double side = nextRandom() < 0.5f ? -1 : 1;
        highSide = crackAngle + side * GetRandomBetween(0.9, 2.2);
        highSideHeight = GetRandomBetween(9.5, 11.5);
        crackTop = GetRandomBetween(7.5, 11);
        crackLean = (nextRandom() < 0.5f ? -1 : 1) * GetRandomBetween(0.1, 0.25);

        // The roots share the circle beside the crack evenly, with a little disorder.
        int rootCount = 5 + (int)(nextRandom() * 1.99f);
        double anglePerRoot = (2 * Math.PI - 2 * FreeAngleAtCrack) / rootCount;
        for (int number = 0; number < rootCount; number++)
        {
            double angle = crackAngle + FreeAngleAtCrack + (number + GetRandomBetween(0.2, 0.8)) * anglePerRoot;
            roots.Add(new Root(angle, GetRandomBetween(0.7, 1.2), GetRandomBetween(10.8, 12.5)));
        }

        for (int number = 0; number < 5; number++)
        {
            double angle = GetRandomBetween(0, 2 * Math.PI);
            bumps.Add(new Bump(angle, GetRandomBetween(2, 9), 0.13, GetRandomBetween(3, 7), GetRandomBetween(0.5, 1.0)));
        }

        // Ledges start above the head of a player.
        for (int number = 0; number < 4; number++)
        {
            double angle = GetRandomBetween(0, 2 * Math.PI);
            bumps.Add(new Bump(angle, GetRandomBetween(3.2, 8), GetRandomBetween(0.2, 0.45), 0.5, GetRandomBetween(0.8, 1.4)));
        }

        for (int number = 0; number < 4; number++)
        {
            splits.Add(new Split(GetRandomBetween(0, 2 * Math.PI), GetRandomBetween(2, 5.5)));
        }
    }

    /// <summary>Creates a stump.</summary>
    /// <param name="crackAngle">The direction of the crack: 0 is east, and a quarter circle is south.</param>
    /// <param name="nextRandom">Gives random numbers from 0 to 1.</param>
    public static StumpShape Create(double crackAngle, Func<float> nextRandom)
    {
        GiantStump stump = new GiantStump(crackAngle, nextRandom);
        stump.FillWood();
        stump.GrowRoots();
        stump.CutCrack();
        stump.FillDownIntoGround();

        // Opposite of the crack there is always wood.
        double distance = stump.GetOuterRadius(crackAngle + Math.PI, 0.5) - 1;
        stump.grid.CleanUp(
            stump.GetCell(-Math.Cos(crackAngle) * distance),
            BuriedBlocks * CellsPerBlock,
            stump.GetCell(-Math.Sin(crackAngle) * distance));
        return new StumpShape(stump.SplitIntoBlocks(), stump.FindHollow());
    }

    /// <summary>
    /// True for all columns that the way through the crack touches, from the hollow to the reach of the
    /// roots.
    /// </summary>
    public static bool IsWay(double crackAngle, int x, int z)
    {
        double along = x * Math.Cos(crackAngle) + z * Math.Sin(crackAngle);
        double across = z * Math.Cos(crackAngle) - x * Math.Sin(crackAngle);
        double halfColumn = (Math.Abs(Math.Cos(crackAngle)) + Math.Abs(Math.Sin(crackAngle))) / 2;
        return along > 3 && x * x + z * z <= Reach * Reach && Math.Abs(across) < SmallestHalfWidth + halfColumn;
    }

    /// <summary>
    /// The chance for moss. The foot of the stump is shady and wet, and further up there is less and
    /// less.
    /// </summary>
    public static float GetSideMoss(int up)
    {
        return Math.Clamp(0.5f - 0.06f * up, 0.05f, 0.5f);
    }

    // ------------------------------------------------------------------ Outline

    private double GetRandomBetween(double smallest, double largest)
    {
        return smallest + nextRandom() * (largest - smallest);
    }

    private void FillWithRandom(double[] numbers, double smallest, double largest)
    {
        for (int number = 0; number < numbers.Length; number++)
        {
            numbers[number] = GetRandomBetween(smallest, largest);
        }
    }

    /// <summary>The distance of the middle of a cell from the middle of the stump, in blocks.</summary>
    private static double GetSidePosition(int cell)
    {
        return (cell + 0.5) / CellsPerBlock - Reach - 0.5;
    }

    /// <summary>The cell at a distance from the middle of the stump. The opposite of GetSidePosition.</summary>
    private int GetCell(double sidePosition)
    {
        return (int)((sidePosition + Reach + 0.5) * CellsPerBlock);
    }

    /// <summary>The height of the middle of a cell above the floor, in blocks.</summary>
    private static double GetUpPosition(int cell)
    {
        return (cell + 0.5) / CellsPerBlock - BuriedBlocks;
    }

    /// <summary>The smallest difference between two directions, from 0 to half a circle.</summary>
    private static double GetAngleBetween(double first, double second)
    {
        return Math.Abs(Math.IEEERemainder(first - second, 2 * Math.PI));
    }

    /// <summary>The distance from the middle to the outside of the trunk.</summary>
    private double GetOuterRadius(double angle, double up)
    {
        // The stump is not a circle: it has some wide bulges, and many narrow furrows that turn a
        // little around the trunk.
        double turned = angle + 0.025 * up;
        double bulges = 0.3 * Math.Cos(2 * angle + phases[0] + 0.06 * up) + 0.2 * Math.Cos(3 * angle + phases[1]);
        double furrows = 0.2 * Math.Cos(17 * turned + phases[2] + 0.4 * Math.Sin(0.5 * up + phases[3]))
            + 0.16 * Math.Cos(29 * turned + phases[4]);
        double radius = 6.9 + bulges + furrows - 0.04 * up;

        // Towards the ground it gets wider, above all where a root begins.
        radius += 0.5 * Math.Exp(-up / 1.5);
        foreach (Root root in roots)
        {
            double distance = GetAngleBetween(angle, root.Angle) / 0.2;
            double ridge = root.Strength * Math.Exp(-distance * distance);
            radius += ridge * (2.4 * Math.Exp(-up / 2.6) + 0.45);
        }

        return radius;
    }

    /// <summary>The distance from the middle to the rotten inner wall.</summary>
    private double GetInnerRadius(double angle, double up)
    {
        double radius = 4.85 + 0.03 * up
            + 0.35 * Math.Cos(2 * angle + phases[5] + 0.12 * up)
            + 0.3 * Math.Cos(3 * angle + phases[6] - 0.2 * up)
            + 0.2 * Math.Cos(7 * angle + phases[7] + 0.5 * up)
            + 0.16 * Math.Cos(13 * angle + phases[8] - 0.3 * up);
        foreach (Bump bump in bumps)
        {
            double aside = GetAngleBetween(angle, bump.Angle) / bump.HalfAngle;
            double above = (up - bump.Up) / bump.HalfHeight;
            radius -= bump.Thickness * Math.Exp(-aside * aside - above * above);
        }

        return Math.Max(radius, 3.3);
    }

    /// <summary>The height of the broken edge in one direction.</summary>
    private double GetTop(double angle)
    {
        // One side still stands higher, because the falling tree tore off the other one.
        double slope = (1 + Math.Cos(GetAngleBetween(angle, highSide))) / 2;
        slope = slope * slope * (0.8 + 0.2 * slope);

        // Between two splinters, the edge goes up or down in a straight line.
        double place = Math.IEEERemainder(angle, 2 * Math.PI) / (2 * Math.PI) + 0.5;
        double position = place * splinters.Length;
        int first = (int)position % splinters.Length;
        double share = position - Math.Floor(position);
        double splinter = splinters[first] * (1 - share) + splinters[(first + 1) % splinters.Length] * share;

        double top = 7.6 + highSideHeight * slope + splinter * (1.1 + 1.9 * slope) + 0.6 * Math.Cos(3 * angle + phases[9]);
        foreach (Split split in splits)
        {
            // A narrow notch: deepest in its middle, and gone 0.075 (about 4 degrees) beside it.
            double aside = GetAngleBetween(angle, split.Angle) / 0.075;
            top -= split.Length * Math.Max(0, 1 - aside);
        }

        return Math.Clamp(top, 5.5, LargestHeight - 0.3);
    }

    // ------------------------------------------------------------------ Filling the wood

    private void FillWood()
    {
        for (int xCell = 0; xCell < grid.SizeX; xCell++)
        {
            for (int zCell = 0; zCell < grid.SizeZ; zCell++)
            {
                double x = GetSidePosition(xCell);
                double z = GetSidePosition(zCell);
                double distance = Math.Sqrt(x * x + z * z);
                if (distance > Reach || distance < 3)
                {
                    continue;
                }

                double angle = Math.Atan2(z, x);
                double top = GetTop(angle) - fibres[xCell / 2, zCell / 2];
                byte outside = distance > 8.4 ? GetLyingWood(angle) : Outside;
                double rottenUpTo = 1.6 + 1.2 * Math.Cos(2 * angle + phases[10]) + 0.6 * Math.Cos(9 * angle + phases[11]);
                for (int upCell = BuriedBlocks * CellsPerBlock; upCell < grid.SizeUp; upCell++)
                {
                    double up = GetUpPosition(upCell);
                    if (up > top)
                    {
                        break;
                    }

                    // The shell gets thinner towards the broken edge.
                    double thinning = 1 - Math.Clamp((top - up) / 3, 0, 1);
                    double depth = GetOuterRadius(angle, up) - 0.3 * thinning - distance;
                    double depthFromInside = distance - GetInnerRadius(angle, up) - 0.7 * thinning;
                    if (depth < 0 || depthFromInside < 0)
                    {
                        continue;
                    }

                    byte material = depth < 0.6 ? outside : Inside;
                    if (depthFromInside < 0.6 && up < rottenUpTo)
                    {
                        material = Rotten;
                    }

                    grid.Set(xCell, upCell, zCell, material);
                }
            }
        }
    }

    /// <summary>The wood for a root that runs in this direction.</summary>
    private static byte GetLyingWood(double angle)
    {
        return Math.Abs(Math.Cos(angle)) > Math.Abs(Math.Sin(angle)) ? OutsideWestEast : OutsideNorthSouth;
    }

    private void GrowRoots()
    {
        const double stepLength = 0.2;
        const double start = 6.6;
        foreach (Root root in roots)
        {
            double angle = root.Angle;
            double bend = GetRandomBetween(-0.03, 0.03);
            double x = Math.Cos(angle) * start;
            double z = Math.Sin(angle) * start;
            for (double distance = start; distance < root.End; distance += stepLength)
            {
                // From 0 at the trunk to 1 at the tip. The root sinks into the ground and gets thinner.
                double progress = (distance - start) / (root.End - start);
                double up = 2.4 * root.Strength * Math.Exp(-1.2 * progress) - 0.75 * progress;
                double radius = (1.4 - 0.6 * progress) * Math.Sqrt(root.Strength);
                grid.FillBall(
                    (x + Reach + 0.5) * CellsPerBlock,
                    (up + BuriedBlocks) * CellsPerBlock,
                    (z + Reach + 0.5) * CellsPerBlock,
                    radius * CellsPerBlock,
                    GetLyingWood(angle),
                    keepOtherMaterials: true);
                angle += bend;
                x += Math.Cos(angle) * stepLength;
                z += Math.Sin(angle) * stepLength;
            }
        }
    }

    /// <summary>
    /// Cuts out the crack. It is widest at the ground, leans to one side, and gets narrower with a
    /// ragged edge until it ends.
    /// </summary>
    private void CutCrack()
    {
        double cosine = Math.Cos(crackAngle);
        double sine = Math.Sin(crackAngle);
        for (int upCell = 0; upCell < crackTop * CellsPerBlock; upCell++)
        {
            double up = (upCell + 0.5) / CellsPerBlock;

            // Near the ground it goes straight up, so that a player fits through it.
            double bend = crackLean * Math.Max(0, up - PassableHeight)
                + 0.3 * Math.Sin(0.9 * up + phases[12]) * Math.Clamp((up - PassableHeight) / 2, 0, 1);
            double halfWidth = 1.15 * Math.Pow(1 - up / crackTop, 0.8);
            for (int xCell = 0; xCell < grid.SizeX; xCell++)
            {
                for (int zCell = 0; zCell < grid.SizeZ; zCell++)
                {
                    double x = GetSidePosition(xCell);
                    double z = GetSidePosition(zCell);
                    double along = x * cosine + z * sine;
                    double across = z * cosine - x * sine - bend;
                    double widthHere = halfWidth + crackJags[across < 0 ? 0 : 1, upCell / 2];
                    if (up < PassableHeight)
                    {
                        widthHere = Math.Max(widthHere, SmallestHalfWidth);
                    }

                    if (along > 2 && Math.Abs(across) < widthHere)
                    {
                        grid.Set(xCell, upCell + BuriedBlocks * CellsPerBlock, zCell, CellGrid.Empty);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Everything that touches the floor level goes on straight down. So nothing hangs in the air
    /// where the ground outside is lower than the floor.
    /// </summary>
    private void FillDownIntoGround()
    {
        const int floorCell = BuriedBlocks * CellsPerBlock;
        for (int xCell = 0; xCell < grid.SizeX; xCell++)
        {
            for (int zCell = 0; zCell < grid.SizeZ; zCell++)
            {
                // The lower side of a root may start up to half a block above the floor.
                int lowestCell = 0;
                while (lowestCell < floorCell + 2 && grid.Get(xCell, lowestCell, zCell) == CellGrid.Empty)
                {
                    lowestCell++;
                }

                byte material = grid.Get(xCell, lowestCell, zCell);
                for (int upCell = 0; upCell < lowestCell && material != CellGrid.Empty; upCell++)
                {
                    grid.Set(xCell, upCell, zCell, material);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Finishing

    private List<StumpBlock> SplitIntoBlocks()
    {
        List<StumpBlock> blocks = new List<StumpBlock>();
        for (int x = -Reach; x <= Reach; x++)
        {
            for (int up = -BuriedBlocks; up < LargestHeight; up++)
            {
                for (int z = -Reach; z <= Reach; z++)
                {
                    int cells = grid.CountCells(x + Reach, up + BuriedBlocks, z + Reach);
                    if (cells == 0)
                    {
                        continue;
                    }

                    List<CellBox> boxes = grid.FindBoxes(x + Reach, up + BuriedBlocks, z + Reach);

                    // Most of the wall is hidden. A whole block of one kind of wood is simpler for the
                    // game than a chiselled one with several.
                    int outsideBox = Math.Max(0, boxes.FindIndex(box => box.Material != Inside));
                    if (cells == CellGrid.CellsInFullBlock && up <= SimpleBlocksUpTo)
                    {
                        boxes = new List<CellBox> { new CellBox(0, 0, 0, 16, 16, 16, boxes[outsideBox].Material) };
                    }

                    blocks.Add(new StumpBlock(x, up, z, boxes));
                }
            }
        }

        return blocks;
    }

    /// <summary>Lists the columns inside, and lets the ground dip a little in some places.</summary>
    private List<(int X, int Z, int Floor)> FindHollow()
    {
        List<(int X, int Z, int Floor)> columns = new List<(int X, int Z, int Floor)>();
        for (int x = -TrunkRadius; x <= TrunkRadius; x++)
        {
            for (int z = -TrunkRadius; z <= TrunkRadius; z++)
            {
                double distance = Math.Sqrt(x * x + z * z);
                int woodCells = grid.CountCells(x + Reach, BuriedBlocks, z + Reach);
                if (woodCells == CellGrid.CellsInFullBlock || distance > GetInnerRadius(Math.Atan2(z, x), 0.5) + 0.8)
                {
                    continue;
                }

                // Only the middle dips, so that the wall always stands on ground.
                bool isDip = distance < 3.2 && woodCells == 0 &&Math.Sin(0.9 * x + phases[13]) + Math.Sin(1.1 * z + phases[14]) > 0.35;
                columns.Add((x, z, isDip ? -1 : 0));
            }
        }

        return columns;
    }
}
