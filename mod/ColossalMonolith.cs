using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>One piece of a hanging vine. The vine hangs beside the stone, on the side that is given
/// as a step of 1 or -1 along X or Z.</summary>
/// <param name="IsEnd">True for the lowest piece.</param>
public sealed record VinePiece(int X, int Up, int Z, int SideX, int SideZ, bool IsEnd);

/// <summary>Everything that belongs to one colossal monolith.</summary>
/// <param name="GlowSpots">Free places below the roof of the niche, where glowworms can hang.</param>
/// <param name="EntranceAngle">The direction of the niche: 0 is east, and a quarter circle is south.</param>
public sealed record ColossalShape(List<MonolithBlock> Blocks, List<VinePiece> Vines, List<(int X, int Up, int Z)> GlowSpots, double EntranceAngle);

/// <summary>
/// The shape of a colossal monolith, 18 to 32 blocks high. Its outline depends on the style of its area.
/// All positions are relative to the middle of the stone. "Up" 0 is the first block above the lowest
/// ground. X runs along the two broad faces, and Z from the back to the front (until the last step,
/// which may turn the whole stone).
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public sealed class ColossalMonolith
{
    // No part is further away from the middle than this, in both directions.
    public const int Reach = 13;

    // This many layers lie below the lowest ground.
    public const int BuriedBlocks = 4;

    public const int SmallestHeight = 18;
    public const int LargestHeight = 32;

    /// <summary>So many blocks above the ground belong to the place of a stone. No stone needs that many, but
    /// with a smaller number, an existing world seed would get stones at places that had none before.</summary>
    public const int FreeHeight = 75;

    // The niche at the front of the foot, in whole blocks. Its roof carries the glowworms.
    private const int NicheDepth = 3;
    private const int NicheHeight = 5;

    // Older versions used so many random numbers for things that are gone. They are still taken, or every
    // stone of an existing world seed would change its shape.
    private const int UnusedRandomNumbers = 1381;

    private const int CellsPerBlock = CellGrid.CellsPerBlock;

    private readonly Func<float> nextRandom;
    private readonly CellGrid grid = new CellGrid(2 * Reach + 1, LargestHeight + BuriedBlocks + 1, 2 * Reach + 1);
    private readonly NaturalStone body;

    // The block layer of the front face at the foot. The niche starts there, and changes the face.
    private int nicheFront;

    private ColossalMonolith(StoneOutline outline, Func<float> nextRandom)
    {
        this.nextRandom = nextRandom;
        body = new NaturalStone(outline, isSmall: false, hasTree: false, nextRandom);
        for (int number = 0; number < UnusedRandomNumbers; number++)
        {
            nextRandom();
        }
    }

    /// <summary>Creates a random colossal monolith of a style.</summary>
    /// <param name="nextRandom">Gives a new random number from 0 to 1 at each call. The same numbers
    /// always make the same stone.</param>
    public static ColossalShape Create(StoneStyle style, Func<float> nextRandom)
    {
        return Create(StoneOutlines.Choose(style, nextRandom), nextRandom);
    }

    /// <summary>The same with a fixed outline.</summary>
    public static ColossalShape Create(StoneOutline outline, Func<float> nextRandom)
    {
        ColossalMonolith stone = new ColossalMonolith(outline, nextRandom);
        stone.FillBody();
        stone.CutCrack();
        stone.CutNiche();
        stone.AddFallenChunks();
        return stone.Finish();
    }

    /// <summary>
    /// Chance for moss on a side of the stone at this height. The foot is quite green, and further up
    /// most of the bare rock stays visible.
    /// </summary>
    public static float GetSideMoss(int up)
    {
        float closenessToGround = Math.Clamp(1f - up / 16f, 0f, 1f);
        return 0.15f + 0.55f * closenessToGround;
    }

    // ------------------------------------------------------------------ Random numbers

    private double GetRandomBetween(double smallest, double largest)
    {
        return smallest + nextRandom() * (largest - smallest);
    }

    private int GetRandomSign()
    {
        return nextRandom() < 0.5f ? -1 : 1;
    }

    // ------------------------------------------------------------------ From cells to blocks

    // One block is 4 cells wide. The middle of the block in the middle of the grid is 0.
    private static double GetSidePosition(int cell)
    {
        return (cell + 0.5) / CellsPerBlock - Reach - 0.5;
    }

    private static double GetUpPosition(int cell)
    {
        return (cell + 0.5) / CellsPerBlock - BuriedBlocks;
    }

    // ------------------------------------------------------------------ The body

    private void FillBody()
    {
        for (int xCell = 0; xCell < grid.SizeX; xCell++)
        {
            for (int upCell = 0; upCell < grid.SizeUp; upCell++)
            {
                for (int zCell = 0; zCell < grid.SizeZ; zCell++)
                {
                    if (body.IsInside(GetSidePosition(xCell), GetUpPosition(upCell), GetSidePosition(zCell)))
                    {
                        grid.Set(xCell, upCell, zCell, Monolith.Rock);
                    }
                }
            }
        }

        nicheFront = (int)Math.Round(FindBroadFace(0, NicheHeight, 1) - 0.5);
    }

    /// <summary>Where the rock of the front or the back starts along Z, seen from the outside.</summary>
    /// <param name="side">1 for the front, -1 for the back.</param>
    private double FindBroadFace(double x, double up, int side)
    {
        int xCell = (int)Math.Floor((x + Reach + 0.5) * CellsPerBlock);
        int upCell = (int)Math.Floor((up + BuriedBlocks) * CellsPerBlock);
        int zCell = side == 1 ? grid.SizeZ - 1 : 0;
        while (zCell >= 0 && zCell < grid.SizeZ && grid.Get(xCell, upCell, zCell) == CellGrid.Empty)
        {
            zCell -= side;
        }

        return GetSidePosition(zCell) + 0.5 * side / CellsPerBlock;
    }

    /// <summary>Broken pieces of the stone around its foot, half sunk into the ground.</summary>
    private void AddFallenChunks()
    {
        // Angles around the stone, in turns. The front is at 0.25, and it stays free for the niche.
        double[] places = { 0.01, 0.48, 0.62, 0.86 };
        foreach (double place in places)
        {
            double angle = (place + (nextRandom() - 0.5) * 0.1) * 2 * Math.PI;
            double size = GetRandomBetween(1.2, 2.2);
            double distance = 0;
            while (body.IsInside(distance * Math.Cos(angle), 1, distance * Math.Sin(angle)))
            {
                distance += 0.25;
            }

            distance = Math.Min(distance + 0.15 * size, Reach - size);

            // A box that is turned in all directions, with cut corners.
            double turn = nextRandom() * Math.PI;
            double tilt = GetRandomBetween(0.2, 0.9);
            double length = size * GetRandomBetween(0.85, 1);
            double breadth = size * GetRandomBetween(0.65, 0.9);
            double thickness = size * GetRandomBetween(0.6, 0.85);
            double middleUp = 0.3 * size;
            for (int xCell = 0; xCell < grid.SizeX; xCell++)
            {
                for (int zCell = 0; zCell < grid.SizeZ; zCell++)
                {
                    double x = GetSidePosition(xCell);
                    double z = GetSidePosition(zCell);
                    double offsetX = x - distance * Math.Cos(angle);
                    double offsetZ = z - distance * Math.Sin(angle);
                    bool isInNiche = Math.Abs(x) <= 2 && z > 0;
                    if (isInNiche || offsetX * offsetX + offsetZ * offsetZ > size * size)
                    {
                        continue;
                    }

                    double along = offsetX * Math.Cos(turn) + offsetZ * Math.Sin(turn);
                    double sideways = (offsetZ * Math.Cos(turn) - offsetX * Math.Sin(turn)) / breadth;
                    for (int upCell = 0; upCell < 8 * CellsPerBlock; upCell++)
                    {
                        double up = GetUpPosition(upCell) - middleUp;
                        double lengthwise = (along * Math.Cos(tilt) + up * Math.Sin(tilt)) / length;
                        double upwards = (up * Math.Cos(tilt) - along * Math.Sin(tilt)) / thickness;
                        double corner = Math.Abs(lengthwise) + Math.Abs(sideways) + Math.Abs(upwards);
                        if (Math.Max(Math.Abs(lengthwise), Math.Max(Math.Abs(sideways), Math.Abs(upwards))) <= 1 && corner <= 1.75)
                        {
                            grid.Set(xCell, upCell, zCell, Monolith.Rock);
                        }
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ Crack and niche

    /// <summary>Cuts one deep, crooked crack near an edge of the back.</summary>
    private void CutCrack()
    {
        double startUp = GetRandomBetween(0.45, 0.8) * body.Height;
        double leanX = body.LeanX * Math.Clamp(startUp / body.Height, 0, 1);
        double x = leanX + GetRandomSign() * 0.95 * body.GetHalfWidth(startUp);
        double length = GetRandomBetween(0.2, 0.35) * body.Height;

        // The crack changes its direction at every corner of this line.
        double drift = GetRandomSign() * 0.45;
        for (double down = 0; down < length; down += 1.0 / CellsPerBlock)
        {
            bool isTurn = Math.Floor(down / 2.5) != Math.Floor((down - 0.25) / 2.5);
            if (isTurn)
            {
                drift = -Math.Sign(drift) * GetRandomBetween(0.15, 0.6);
            }

            x += drift / CellsPerBlock;
            double up = startUp - down;
            double progress = down / length;
            double halfWidth = progress < 0.6 ? 0.5 : 0.25;
            double depth = 2.0 - 1.2 * progress;
            double face = FindBroadFace(x, up, -1);
            int upCell = (int)Math.Floor((up + BuriedBlocks) * CellsPerBlock);
            for (int xCell = 0; xCell < grid.SizeX; xCell++)
            {
                for (int zCell = 0; zCell < grid.SizeZ; zCell++)
                {
                    bool isInWidth = Math.Abs(GetSidePosition(xCell) - x) <= halfWidth;
                    bool isInDepth = GetSidePosition(zCell) - face < depth;
                    if (isInWidth && isInDepth)
                    {
                        grid.Set(xCell, upCell, zCell, CellGrid.Empty);
                    }
                }
            }
        }
    }

    /// <summary>Lists the blocks of the niche: 3 wide, with a pointed roof.</summary>
    private static IEnumerable<(int X, int Up)> GetNicheColumns()
    {
        for (int x = -1; x <= 1; x++)
        {
            int columnHeight = x == 0 ? NicheHeight : NicheHeight - 2;
            for (int up = 0; up < columnHeight; up++)
            {
                yield return (x, up);
            }
        }
    }

    private void CutNiche()
    {
        int lastLayer = nicheFront - NicheDepth + 1;
        foreach ((int x, int up) in GetNicheColumns())
        {
            int firstCellX = (x + Reach) * CellsPerBlock;
            int firstCellUp = (up + BuriedBlocks) * CellsPerBlock;
            for (int xCell = firstCellX; xCell < firstCellX + CellsPerBlock; xCell++)
            {
                for (int upCell = firstCellUp; upCell < firstCellUp + CellsPerBlock; upCell++)
                {
                    for (int zCell = (lastLayer + Reach) * CellsPerBlock; zCell < grid.SizeZ; zCell++)
                    {
                        grid.Set(xCell, upCell, zCell, CellGrid.Empty);
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ Finishing

    private ColossalShape Finish()
    {
        // The fallen pieces lie in the same ground as the stone. For the check that nothing floats, connect
        // everything with a temporary floor in the lowest layer.
        ConnectToFloor();
        grid.CleanUp(Reach * CellsPerBlock, 0, Reach * CellsPerBlock);

        bool isTurned = nextRandom() < 0.5f;
        List<MonolithBlock> blocks = new List<MonolithBlock>();
        for (int blockX = 0; blockX <= 2 * Reach; blockX++)
        {
            for (int blockUp = 1; blockUp < grid.SizeUp / CellsPerBlock; blockUp++)
            {
                for (int blockZ = 0; blockZ <= 2 * Reach; blockZ++)
                {
                    if (grid.CountCells(blockX, blockUp, blockZ) == 0)
                    {
                        continue;
                    }

                    List<CellBox> boxes = grid.FindBoxes(blockX, blockUp, blockZ);
                    CellBox wholeBlock = new CellBox(0, 0, 0, 16, 16, 16, Monolith.Rock);
                    bool isFull = boxes.Count == 1 && boxes[0] == wholeBlock;
                    MonolithPart part = isFull ? MonolithPart.FullRock : MonolithPart.ChiselledRock;
                    List<CellBox> usedBoxes = isFull ? new List<CellBox>() : boxes;
                    blocks.Add(new MonolithBlock(blockX - Reach, blockUp - BuriedBlocks, blockZ - Reach, part, usedBoxes));
                }
            }
        }

        List<(int X, int Up, int Z)> glowSpots = FindGlowSpots();
        if (isTurned)
        {
            blocks = blocks.ConvertAll(Turn);
            glowSpots = glowSpots.ConvertAll(spot => (spot.Z, spot.Up, spot.X));
        }

        return new ColossalShape(blocks, FindVines(blocks), glowSpots, isTurned ? 0 : Math.PI / 2);
    }

    private void ConnectToFloor()
    {
        // The level of the lowest ground, as a cell of the grid.
        int groundCell = BuriedBlocks * CellsPerBlock;
        for (int xCell = 0; xCell < grid.SizeX; xCell++)
        {
            for (int zCell = 0; zCell < grid.SizeZ; zCell++)
            {
                // What enters the ground goes on down to the floor.
                bool isInGround = grid.Get(xCell, groundCell - 1, zCell) != CellGrid.Empty;
                int highestCell = isInGround ? groundCell - 1 : CellsPerBlock - 1;
                for (int upCell = 0; upCell <= highestCell; upCell++)
                {
                    grid.Set(xCell, upCell, zCell, Monolith.Rock);
                }
            }
        }
    }

    /// <summary>Swaps X and Z, so that the broad faces look to the east and west.</summary>
    public static MonolithBlock Turn(MonolithBlock block)
    {
        List<CellBox> boxes = block.Boxes.ConvertAll(box => new CellBox(box.Z1, box.Up1, box.X1, box.Z2, box.Up2, box.X2, box.Material));
        return new MonolithBlock(block.Z, block.Up, block.X, block.Part, boxes);
    }

    /// <summary>The places directly below the roof of the niche.</summary>
    private List<(int X, int Up, int Z)> FindGlowSpots()
    {
        List<(int X, int Up, int Z)> spots = new List<(int X, int Up, int Z)>();
        for (int depth = 0; depth < NicheDepth; depth++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int up = (x == 0 ? NicheHeight : NicheHeight - 2) - 1;
                int z = nicheFront - depth;

                // A single box means that the block is full rock and not chiselled.
                bool hasRoof = grid.CountCells(x + Reach, up + 1 + BuriedBlocks, z + Reach) == CellGrid.CellsInFullBlock
                    && grid.FindBoxes(x + Reach, up + 1 + BuriedBlocks, z + Reach).Count == 1;
                if (hasRoof && nextRandom() < 0.7f)
                {
                    spots.Add((x, up, z));
                }
            }
        }

        return spots;
    }

    /// <summary>Lets vines hang from some ledges and from the edges of the top.</summary>
    private List<VinePiece> FindVines(List<MonolithBlock> blocks)
    {
        const float vineChance = 0.16f;
        const int lowestStart = 6;
        HashSet<(int X, int Up, int Z)> allBlocks = new HashSet<(int X, int Up, int Z)>();
        HashSet<(int X, int Up, int Z)> fullBlocks = new HashSet<(int X, int Up, int Z)>();
        foreach (MonolithBlock block in blocks)
        {
            allBlocks.Add((block.X, block.Up, block.Z));
            if (block.Part == MonolithPart.FullRock)
            {
                fullBlocks.Add((block.X, block.Up, block.Z));
            }
        }

        List<VinePiece> vines = new List<VinePiece>();
        HashSet<(int X, int Up, int Z)> usedPlaces = new HashSet<(int X, int Up, int Z)>();
        foreach (MonolithBlock block in blocks)
        {
            // A vine starts at a block near the edge of a ledge: there is nothing or only a thin
            // layer above it.
            bool isBelowLedge = !fullBlocks.Contains((block.X, block.Up + 1, block.Z));
            bool canStart = isBelowLedge && block.Part == MonolithPart.FullRock && block.Up >= lowestStart;
            if (!canStart || nextRandom() >= vineChance)
            {
                continue;
            }

            int length = 2 + (int)(nextRandom() * 5);
            foreach ((int sideX, int sideZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                // Count how far the vine can hang down with a full block of rock behind it.
                int possibleLength = 0;
                while (possibleLength < length)
                {
                    (int X, int Up, int Z) place = (block.X + sideX, block.Up - possibleLength, block.Z + sideZ);
                    bool hasRockBehind = fullBlocks.Contains((block.X, place.Up, block.Z));
                    if (allBlocks.Contains(place) || usedPlaces.Contains(place) || !hasRockBehind || place.Up < 1)
                    {
                        break;
                    }

                    possibleLength++;
                }

                if (possibleLength < 2)
                {
                    continue;
                }

                for (int piece = 0; piece < possibleLength; piece++)
                {
                    (int X, int Up, int Z) place = (block.X + sideX, block.Up - piece, block.Z + sideZ);
                    usedPlaces.Add(place);
                    vines.Add(new VinePiece(place.X, place.Up, place.Z, sideX, sideZ, piece == possibleLength - 1));
                }

                break;
            }
        }

        return vines;
    }
}
