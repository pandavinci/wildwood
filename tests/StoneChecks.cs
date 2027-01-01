using System;
using System.Collections.Generic;
using System.Linq;
using Wildwood;

/// <summary>Checks for the shapes of the standing stones.</summary>
public static class StoneChecks
{
    public static void Run()
    {
        // Taken from version 0.11.1. The same seed must give the same blocks in every later version.
        (int Style, int Seed, ulong Small, ulong Colossal)[] oldStones =
        {
            (0, 1, 0xCCB84E2F8061F3F8, 0x5F2E8C27D44C7202),
            (0, 2, 0x71672597504A4729, 0xA4AFCFEB1EBCA481),
            (1, 1, 0x6D2CF8B0B8D3E2C5, 0xD7CCA2B1E6F71268),
            (1, 2, 0x598A20733D17458B, 0x881A12A018E0426D),
            (2, 1, 0x254BA3631CBDC698, 0x713EEADDF4A40860),
            (2, 2, 0x9A171CC6A061822A, 0x0C4059FD7B4E0D0B),
            (3, 1, 0x8015DB243525CCCF, 0x8428A6F76C277287),
            (3, 2, 0x71672597504A4729, 0xA4AFCFEB1EBCA481),
            (4, 1, 0xAAC4ED4639087E7A, 0x65E63F367C5E6F41),
            (4, 2, 0x9FE1B9E0C0228619, 0xCF5E9209EA273827),
        };
        foreach ((int number, int seed, ulong small, ulong colossal) in oldStones)
        {
            StoneStyle style = (StoneStyle)number;
            Random smallRandom = new Random(seed);
            Random colossalRandom = new Random(seed);
            ulong smallHash = GetHash(Monolith.Create(style, seed == 1, () => (float)smallRandom.NextDouble()));
            ColossalShape shape = ColossalMonolith.Create(style, () => (float)colossalRandom.NextDouble());
            ulong colossalHash = shape.Vines.Aggregate(GetHash(shape.Blocks), (hash, vine) => Add(Add(Add(hash, vine.X), vine.Up), vine.Z));
            Check(smallHash == small && colossalHash == colossal, $"stones {style} (seed {seed}) must stay as they were in 0.11.1");
        }

        // The same for the map of the styles.
        long map = 0;
        for (int x = 0; x < 200; x++)
        {
            for (int z = 0; z < 200; z++)
            {
                map = unchecked(map * 31 + (int)StoneStyles.GetStyleOfChunk(319151634, x * 16, z * 16));
            }
        }

        Check(map == -6181673234646056564, "the areas of the styles must stay as they were in 0.11.1");

        foreach (StoneStyle style in Enum.GetValues<StoneStyle>())
        {
            foreach (StoneOutline outline in StoneOutlines.GetOutlines(style))
            {
                for (int seed = 0; seed < 2; seed++)
                {
                    Random random = new Random(seed);
                    ColossalShape shape = ColossalMonolith.Create(outline, () => (float)random.NextDouble());
                    CheckShape(shape, $"{style} {outline} {seed}");
                }
            }
        }
    }

    private static void CheckShape(ColossalShape shape, string name)
    {
        int GetArea(int up) => shape.Blocks.Count(block => block.Up == up);
        int top = shape.Blocks.Max(block => block.Up);
        Check(GetArea(2) > 1.5 * GetArea(3 * top / 4), $"{name} must be broader at its foot, but has {GetArea(2)} and {GetArea(3 * top / 4)} blocks");
        List<MonolithBlock> foot = shape.Blocks.FindAll(block => block.Up == 2);
        int width = foot.Max(block => block.X) - foot.Min(block => block.X) + 1;
        Check(top < 2.2 * width, $"{name} must be stout, but it is {top + 1} high and {width} wide");

        // Above the fallen pieces, the stone must not be thin.
        List<MonolithBlock> middle = shape.Blocks.FindAll(block => block.Up == top / 3);
        double sizeX = middle.Max(block => block.X) - middle.Min(block => block.X) + 1;
        double sizeZ = middle.Max(block => block.Z) - middle.Min(block => block.Z) + 1;
        Check(Math.Max(sizeX, sizeZ) <= 1.55 * Math.Min(sizeX, sizeZ), $"{name} must not be as thin as {sizeX} x {sizeZ}");

        // The way into the niche is free, and there is a niche.
        HashSet<(int, int, int)> blocks = shape.Blocks.Select(block => (block.X, block.Up, block.Z)).ToHashSet();
        bool isTurned = shape.EntranceAngle == 0;
        int freeInside = 0;
        for (int across = -1; across <= 1; across++)
        {
            for (int up = 0; up < 3; up++)
            {
                int way = ColossalMonolith.Reach;
                while (way > 0 && !blocks.Contains(isTurned ? (way, up, across) : (across, up, way)))
                {
                    way--;
                }

                freeInside = Math.Max(freeInside, way);
                bool hasWall = blocks.Contains(isTurned ? (way + 2, up, 3) : (3, up, way + 2));
                Check(way > 0 && hasWall, $"{name} must have a niche with a free entrance");
            }
        }

        Check(freeInside <= ColossalMonolith.Reach - 4, $"the niche of {name} must be deep enough");
        Check(shape.GlowSpots.Count > 0, $"the niche of {name} must have a roof");
    }

    private static ulong GetHash(List<MonolithBlock> blocks)
    {
        ulong hash = 14695981039346656037;
        foreach (MonolithBlock block in blocks)
        {
            hash = Add(Add(Add(Add(hash, block.X), block.Up), block.Z), (int)block.Part);
            foreach (CellBox box in block.Boxes)
            {
                hash = new[] { box.X1, box.Up1, box.Z1, box.X2, box.Up2, box.Z2, box.Material }.Aggregate(hash, Add);
            }
        }

        return hash;
    }

    private static ulong Add(ulong hash, int number)
    {
        return unchecked((hash ^ (uint)number) * 1099511628211);
    }

    private static void Check(bool isCorrect, string rule)
    {
        if (!isCorrect)
        {
            throw new Exception("Check failed: " + rule);
        }
    }
}
