using System;
using System.Collections.Generic;
using System.Linq;

namespace Wildwood;

/// <summary>
/// What a pond, or a stretch of a lake, creek or river, has much or little of. 1 is normal. So the waters
/// do not all look the same.
/// </summary>
public sealed record WaterCharacter(string Name, int Weight, double Stones, double Wood, double Flowers, double Reeds, double Lilies)
{
    public static readonly WaterCharacter[] All =
    {
        new WaterCharacter("stony", 18, 1.7, 0.5, 0.5, 0.3, 0.5),
        new WaterCharacter("woody", 16, 0.7, 1.9, 0.7, 0.5, 0.6),
        new WaterCharacter("flowery", 16, 0.9, 0.5, 2, 0.4, 1),
        new WaterCharacter("reedy", 14, 0.6, 0.7, 0.7, 2, 0.8),
        new WaterCharacter("full of lilies", 12, 0.7, 0.6, 0.8, 0.6, 2.2),
        new WaterCharacter("a bit of everything", 16, 1.2, 1, 1.2, 1, 1.2),
        new WaterCharacter("sparse", 8, 0.3, 0.3, 0.4, 0.3, 0.3),
    };

    // See MonolithSites.GetRandomNumber.
    private const int CharacterQuestion = 606;

    // Lakes, creeks and rivers change after about this many blocks, because no chunk can see all of them.
    private const int AreaSize = 128;

    /// <summary>The number of the character of a pond, in the list of all characters.</summary>
    public static int ChooseForPond(long worldSeed, (int X, int Z) firstColumn)
    {
        // The weights add up to 100.
        int number = MonolithSites.GetRandomNumber(worldSeed, firstColumn.X, firstColumn.Z, CharacterQuestion) % 100;
        int character = 0;
        while (number >= All[character].Weight)
        {
            number -= All[character].Weight;
            character++;
        }

        return character;
    }

    /// <summary>The same for longer water.</summary>
    public static int ChooseForArea(long worldSeed, int x, int z)
    {
        return ChooseForPond(worldSeed, (-1 - x / AreaSize, -1 - z / AreaSize));
    }
}

/// <summary>A log or stump in the water.</summary>
/// <param name="AlongX">The direction of a log.</param>
public sealed record WoodInWater(List<ShapeBlock> Shape, bool IsStump, bool AlongX);

/// <summary>
/// All stones and wood that one chunk puts into one body of water and onto its banks. Nothing is planned in
/// open water far from the bank, and running water always keeps a free way. This file only does the math, so
/// that it can be tested without the game.
/// </summary>
public sealed class WaterPlan
{
    // Narrower water has nothing in its middle.
    private const int NarrowWater = 6;

    // Where a river is at least so wide, it has as much wood as a lake. This counts for each place.
    private const int WideRiver = 7;

    // Two stumps are never closer together than this.
    private const int StumpDistance = 8;

    // Wider water needs no check for a free way.
    private const int WideWater = 12;

    // One group or piece for this many blocks of bank. Ponds get more than long banks.
    private const double BankPerGroupAtPond = 9;
    private const double BankPerGroup = 14;
    private const double BankPerStoneInWaterAtPond = 11;
    private const double BankPerStoneInWater = 18;
    private const double BankPerFlatRock = 40;
    private const double BankPerBranchAtPond = 11;
    private const double BankPerBranch = 15;
    private const double BankPerLogAtPond = 45;
    private const double BankPerLog = 80;
    private const int MostLogsAndStumps = 3;

    private const int BranchAttempts = 5;
    private const int LogAttempts = 50;
    private const int FlatRockAttempts = 8;
    private const double StumpShare = 0.3;

    // Smaller ponds have no room for flat rocks and rock formations.
    private const int LargerPond = 45;
    private const double PondsWithFormation = 1 / 25.0;

    // A lake has many chunks along its shore, and each of them has its own try.
    private const double LakeChunksWithFormation = 1 / 200.0;

    // In narrow water, the current washes loose wood away. Only so many chunks keep some, with an amount of 1.
    private const double NarrowStretchesWithWood = 0.14;
    private const double BankOfWholeStretch = 40;

    // Below a wide ravine, so much of the water reaches in under the rock. It catches the wood.
    private const double SmallestOverhang = 0.3;
    private const int OverhangHeight = 4;
    private const double WideRavinesWithWood = 0.4;

    private readonly WaterBody water;
    private readonly int startX;
    private readonly int startZ;
    private readonly List<Bank> banks;
    private readonly Func<int, int, WaterColumn?> getColumn;
    private readonly Func<int, int, int, bool> isFree;
    private readonly Func<float> nextRandom;
    private readonly HashSet<(int X, int Y, int Z)> taken = new HashSet<(int X, int Y, int Z)>();

    // Columns of water below a stone, a flat rock or washed up wood.
    private readonly HashSet<(int X, int Z)> covered = new HashSet<(int X, int Z)>();

    public List<List<ShapeBlock>> Boulders { get; } = new List<List<ShapeBlock>>();
    public List<List<ShapeBlock>> FlatRocks { get; } = new List<List<ShapeBlock>>();

    /// <summary>The stones of a rare rock formation at the shore, usually none.</summary>
    public List<List<ShapeBlock>> Formation { get; private set; } = new List<List<ShapeBlock>>();
    public List<List<ShapeBlock>> Branches { get; } = new List<List<ShapeBlock>>();
    public List<WoodInWater> Wood { get; } = new List<WoodInWater>();

    /// <summary>True if a wide ravine has caught wood.</summary>
    public bool HasJumble { get; private set; }

    /// <summary>A column of water with land beside it, and the direction to the land.</summary>
    private readonly record struct Bank(int X, int Z, int ToLandX, int ToLandZ)
    {
        /// <summary>The direction of the bank, seen from above. The water flows along it.</summary>
        public double Along => Math.Atan2(ToLandX, -ToLandZ);
    }

    private WaterPlan(
        WaterBody water, int startX, int startZ, Func<int, int, WaterColumn?> getColumn, Func<int, int, int, bool> isFree, Func<float> nextRandom)
    {
        this.water = water;
        this.startX = startX;
        this.startZ = startZ;
        banks = FindBanks(water, startX, startZ);
        this.getColumn = getColumn;
        this.isFree = isFree;
        this.nextRandom = nextRandom;
    }

    /// <param name="stoneAmount">From the settings. 1 is normal.</param>
    /// <param name="woodAmount">From the settings. 1 is normal.</param>
    /// <param name="getColumn">Returns null where nothing may be built.</param>
    /// <param name="isFree">True if a block may be placed here.</param>
    public static WaterPlan Create(
        WaterBody water,
        WaterCharacter character,
        int startX,
        int startZ,
        double stoneAmount,
        double woodAmount,
        Func<int, int, WaterColumn?> getColumn,
        Func<int, int, int, bool> isFree,
        Func<float> nextRandom)
    {
        WaterPlan plan = new WaterPlan(water, startX, startZ, getColumn, isFree, nextRandom);
        if (water.Columns.Count < WaterBody.SmallestPond || plan.banks.Count == 0)
        {
            return plan;
        }

        double wood = woodAmount * character.Wood;
        double stones = stoneAmount * character.Stones;
        bool isPond = water.Kind == WaterKind.Pond;
        plan.AddFormation(stoneAmount);

        // Then the logs, because they need the most room.
        bool isWideRavine = water.IsRunning && plan.IsWideRavine();
        List<Bank> withWood = isWideRavine ? new List<Bank>() : plan.banks.FindAll(bank => plan.KeepsWood(bank.X, bank.Z));
        if (isWideRavine && plan.nextRandom() < WideRavinesWithWood * wood)
        {
            plan.AddJumble();
        }

        plan.AddLogs(withWood, Math.Min(MostLogsAndStumps, plan.Count(withWood, isPond ? BankPerLogAtPond : BankPerLog, wood)));
        if (!isWideRavine)
        {
            plan.AddDriftwood(plan.banks.FindAll(bank => !plan.KeepsWood(bank.X, bank.Z)), wood);
        }

        plan.AddFlatRocks(stones);
        plan.AddBoulders(stones);
        plan.AddBranches(withWood, plan.Branches.Count + plan.Count(withWood, isPond ? BankPerBranchAtPond : BankPerBranch, wood));
        return plan;
    }

    private int Count(List<Bank> places, double blocksPerPiece, double amount)
    {
        return places.Count == 0 ? 0 : (int)(places.Count / blocksPerPiece * amount + nextRandom());
    }

    private Bank ChooseBank(List<Bank> places) => places[Math.Min((int)(nextRandom() * places.Count), places.Count - 1)];

    /// <summary>False where the current washes wood away: in narrow running water, and at the bottom of a ravine.</summary>
    private bool KeepsWood(int x, int z)
    {
        return !water.IsRunning || (water.GetWidth(x, z, WideRiver) >= WideRiver && !IsInRavine(x, z));
    }

    private bool KeepsWood(List<ShapeBlock> shape)
    {
        return !water.IsRunning || shape.TrueForAll(block => !water.Columns.Contains((block.X, block.Z)) || KeepsWood(block.X, block.Z));
    }

    /// <summary>True if there is high land close by on two opposite sides.</summary>
    private bool IsInRavine(int x, int z)
    {
        const int reach = 12;
        const int highBank = 3;
        int surface = getColumn(x, z)?.Water ?? -1;
        bool HasHighBank(int stepX, int stepZ) => Enumerable.Range(1, reach).Any(step =>
            getColumn(x + step * stepX, z + step * stepZ) is { IsWet: false } land && land.Ground > surface + highBank);
        return (HasHighBank(1, 0) && HasHighBank(-1, 0)) || (HasHighBank(0, 1) && HasHighBank(0, -1));
    }

    private double Between(double smallest, double largest) => WoodShape.GetBetween(nextRandom, smallest, largest);

    private bool Fits(List<ShapeBlock> shape)
    {
        return shape.TrueForAll(block => !taken.Contains((block.X, block.Y, block.Z)) && isFree(block.X, block.Y, block.Z));
    }

    private void Take(List<ShapeBlock> shape, bool coversWater)
    {
        foreach (ShapeBlock block in shape)
        {
            taken.Add((block.X, block.Y, block.Z));
            if (coversWater && water.Columns.Contains((block.X, block.Z)))
            {
                covered.Add((block.X, block.Z));
            }
        }
    }

    /// <summary>
    /// True if at least half of the width, and at least two columns, stay free beside something. In narrow water
    /// it must also lie at the bank. With only one free column, pieces at opposite banks could close the water.
    /// </summary>
    private bool KeepsWay(List<ShapeBlock> shape)
    {
        HashSet<(int X, int Z)> closed = new HashSet<(int X, int Z)>(shape.Select(block => (block.X, block.Z)));
        bool isWide = true;
        foreach ((int x, int z) in closed.Where(water.Columns.Contains))
        {
            bool isAtBank = WaterBody.Sides.Any(side => !water.Columns.Contains((x + side.X, z + side.Z)));
            if (!isAtBank && water.GetWidth(x, z, NarrowWater) < NarrowWater)
            {
                return false;
            }

            (int width, int free) = (WideWater, WideWater);
            foreach ((int stepX, int stepZ) in new[] { (1, 0), (0, 1) })
            {
                int widthHere = 1;
                int freeHere = 0;
                foreach (int direction in new[] { -1, 1 })
                {
                    (int X, int Z) next = (x + direction * stepX, z + direction * stepZ);
                    while (widthHere < WideWater && water.Columns.Contains(next))
                    {
                        widthHere++;
                        freeHere += closed.Contains(next) || covered.Contains(next) ? 0 : 1;
                        next = (next.X + direction * stepX, next.Z + direction * stepZ);
                    }
                }

                (width, free) = widthHere < width ? (widthHere, freeHere) : (width, free);
            }

            // The next chunk can not know what lies here. So both keep their last column free.
            bool isAtBorder = water.Kind != WaterKind.Pond && (x <= startX || x >= startX + 31 || z <= startZ || z >= startZ + 31);
            if (width < WideWater && (isAtBorder || free < 2 || 2 * free < width))
            {
                return false;
            }

            isWide &= width >= WideWater;
        }

        // Where the water turns, two pieces can close it although every row has a free column.
        if (isWide)
        {
            return true;
        }

        const int reach = 5;
        HashSet<(int X, int Z)> near = new HashSet<(int X, int Z)>();
        for (int x = shape.Min(block => block.X) - reach; x <= shape.Max(block => block.X) + reach; x++)
        {
            for (int z = shape.Min(block => block.Z) - reach; z <= shape.Max(block => block.Z) + reach; z++)
            {
                if (water.Columns.Contains((x, z)))
                {
                    near.Add((x, z));
                }
            }
        }

        return MagicalPlan.KeepsWaterConnected(near, (x, z) => closed.Contains((x, z)) || covered.Contains((x, z)));
    }

    // ------------------------------------------------------------------ Stones

    /// <summary>A few large stones at the shore. This is rare, and smaller than at the magical ponds.</summary>
    private void AddFormation(double stoneAmount)
    {
        bool isLake = water.Kind == WaterKind.Lake;
        double chance = (isLake ? LakeChunksWithFormation : PondsWithFormation) * stoneAmount;
        if (nextRandom() >= chance || water.IsRunning || water.Columns.Count < LargerPond)
        {
            return;
        }

        // RockFormations knows only ponds. So it sees the part of the water around one bank.
        const int toMiddle = 5;
        const int reach = 9;
        Bank bank = ChooseBank(banks);
        (int middleX, int middleZ) = (bank.X - toMiddle * bank.ToLandX, bank.Z - toMiddle * bank.ToLandZ);
        Dictionary<(int X, int Z), int> bottoms = new Dictionary<(int X, int Z), int>();
        int surface = getColumn(bank.X, bank.Z)?.Water ?? -1;
        for (int x = middleX - reach; x <= middleX + reach; x++)
        {
            for (int z = middleZ - reach; z <= middleZ + reach; z++)
            {
                if (water.Columns.Contains((x, z)) && getColumn(x, z) is { IsWet: true } column && column.Water == surface)
                {
                    bottoms[(x, z)] = column.Ground;
                }
            }
        }

        if (bottoms.Count < LargerPond)
        {
            return;
        }

        PondShape pond = new PondShape(surface, bottoms);
        if (nextRandom() < 0.5f)
        {
            // Three neighbours out of a ring of stones.
            Formation = RockFormations.Plan(PondFormation.StoneRing, pond, getColumn, taken, nextRandom).Take(3).ToList();
        }

        if (Formation.Count == 0)
        {
            Formation = RockFormations.Plan(PondFormation.BalancedStones, pond, getColumn, taken, nextRandom);
        }

        if (!Formation.TrueForAll(Fits))
        {
            Formation.Clear();
        }

        Formation.ForEach(stone => Take(stone, coversWater: true));
    }

    /// <summary>Low rocks at the side of the water, and some on the bottom.</summary>
    private void AddFlatRocks(double stones)
    {
        if (!water.IsRunning && water.Columns.Count < LargerPond)
        {
            return;
        }

        int count = Count(banks, BankPerFlatRock, stones);
        for (int attempt = 0; attempt < FlatRockAttempts * count && FlatRocks.Count < count; attempt++)
        {
            Bank bank = ChooseBank(banks);
            float choice = nextRandom();
            bool isLow = nextRandom() < 0.5f;
            double radius = water.IsRunning ? Between(0.9, 1.6) : Between(1.1, 2.6);

            // How far its middle is on the land. The edge of the bank is at half a block.
            double toLand;
            int? top;
            if (water.IsRunning || choice < 0.45f)
            {
                toLand = radius + 0.5 - Between(0, water.IsRunning ? 1 : 1.2 * radius);
                (int landX, int landZ) = GetPlace(bank, toLand);
                top = getColumn(landX, landZ) is { IsWet: false } land ? land.Ground + 1 : null;
            }
            else if (choice < 0.7f)
            {
                // Level with the water, or half a block higher.
                toLand = -Between(0.3, 1.5);
                top = getColumn(bank.X, bank.Z)?.Water + (isLow ? 1 : 0);
            }
            else
            {
                toLand = -Between(radius, 5);
                (int bottomX, int bottomZ) = GetPlace(bank, toLand);
                top = getColumn(bottomX, bottomZ) is { IsWet: true } bottom ? bottom.Ground + 1 : null;
            }

            List<ShapeBlock>? rock = top == null ? null : SmallBoulder.TryPlanFlat(
                bank.X + 0.5 + toLand * bank.ToLandX, bank.Z + 0.5 + toLand * bank.ToLandZ, radius, top.Value, isLow, getColumn, nextRandom);
            if (rock != null && KeepsWay(rock) && Fits(rock))
            {
                FlatRocks.Add(rock);
                Take(rock, coversWater: true);
            }
        }
    }

    private static (int X, int Z) GetPlace(Bank bank, double toLand)
    {
        return ((int)Math.Floor(bank.X + 0.5 + toLand * bank.ToLandX), (int)Math.Floor(bank.Z + 0.5 + toLand * bank.ToLandZ));
    }

    private void AddBoulders(double stones)
    {
        bool isPond = water.Kind == WaterKind.Pond;

        // Loose groups at the edge. Some lie on the bank, and some half in the water.
        int groups = Count(banks, isPond ? BankPerGroupAtPond : BankPerGroup, stones);
        for (int group = 0; group < groups; group++)
        {
            Bank bank = ChooseBank(banks);
            bool isSmall = water.IsRunning || water.Columns.Count < 40 || water.GetWidth(bank.X, bank.Z, NarrowWater) < NarrowWater;
            double largest = Between(0.7, isSmall ? 1.05 : 1.5);

            // At running water they lie on the bank, and most reach a little over its edge.
            double toLand = water.IsRunning ? largest + 0.5 - Between(-0.6, 0.9) : Between(-0.8, 2);
            AddGroup(bank, toLand, 2 + (int)(nextRandom() * 2.99f), largest, getColumn);
        }

        // Single stones further in, on the bottom.
        int stonesInWater = Count(banks, isPond ? BankPerStoneInWaterAtPond : BankPerStoneInWater, stones);
        for (int stone = 0; stone < stonesInWater; stone++)
        {
            AddGroup(
                ChooseBank(banks),
                -Between(1.5, 4),
                1,
                Between(SmallBoulder.SmallestRadius, 0.95),
                (x, z) => getColumn(x, z) is { IsWet: true } column ? column : null);
        }
    }

    private void AddGroup(Bank bank, double toLand, int count, double largest, Func<int, int, WaterColumn?> getPlace)
    {
        List<List<ShapeBlock>> group = SmallBoulder.PlanGroup(
            bank.X + 0.5 + toLand * bank.ToLandX,
            bank.Z + 0.5 + toLand * bank.ToLandZ,
            count,
            largest,
            getPlace,
            new HashSet<(int X, int Y, int Z)>(taken),
            nextRandom);
        foreach (List<ShapeBlock> boulder in group)
        {
            if (KeepsWay(boulder) && Fits(boulder))
            {
                Boulders.Add(boulder);
                Take(boulder, coversWater: true);
            }
        }
    }

    // ------------------------------------------------------------------ Wood

    /// <summary>Branches in still or wide water, in any direction.</summary>
    /// <param name="most">Stops when there are so many branches, together with the ones from before.</param>
    private void AddBranches(List<Bank> places, int most)
    {
        int attempts = BranchAttempts * (most - Branches.Count);
        for (int attempt = 0; attempt < attempts && Branches.Count < most; attempt++)
        {
            Bank bank = ChooseBank(places);
            int inwards = (int)(nextRandom() * 2.99f);
            List<ShapeBlock>? branch = SunkenWood.PlanBranch(bank.X - inwards * bank.ToLandX, bank.Z - inwards * bank.ToLandZ, getColumn, nextRandom);
            if (branch != null && KeepsWood(branch))
            {
                AddBranch(branch, needsWay: false);
            }
        }
    }

    private void AddBranch(List<ShapeBlock>? branch, bool needsWay)
    {
        if (branch != null && Fits(branch) && (!needsWay || KeepsWay(branch)))
        {
            Branches.Add(branch);
            Take(branch, needsWay);
        }
    }

    /// <summary>Branches in narrow water: rarely any, and only what the current has pushed to the side.</summary>
    private void AddDriftwood(List<Bank> places, double wood)
    {
        double chance = NarrowStretchesWithWood * wood * Math.Min(1, places.Count / BankOfWholeStretch);
        int branches = nextRandom() < chance ? 1 + (int)(nextRandom() * 1.99f) : 0;
        for (int attempt = 0; attempt < 4 * BranchAttempts * branches && Branches.Count < branches; attempt++)
        {
            Bank bank = ChooseBank(places);
            AddBranch(SunkenWood.PlanBranch(bank.X, bank.Z, getColumn, nextRandom, GetCurrent(bank)), needsWay: true);
        }
    }

    /// <summary>Along the bank, downstream or upstream, because nobody can tell from a column of still water.</summary>
    private double GetCurrent(Bank bank)
    {
        return bank.Along + (nextRandom() < 0.5f ? Math.PI : 0) + Between(-0.15, 0.15);
    }

    private void AddDriftLog(Bank bank)
    {
        double angle = GetCurrent(bank);
        List<ShapeBlock>? log = SunkenWood.PlanDriftLog(bank.X, bank.Z, angle, getColumn, nextRandom);
        if (log != null && Fits(log))
        {
            Wood.Add(new WoodInWater(log, IsStump: false, WoodShape.GetLying(angle) == WoodShape.WestEast));
            Take(log, coversWater: false);
        }
    }

    /// <summary>
    /// True for a ravine that is wider at its bottom than at its top. There, the ground beside the water is the
    /// rock high above it, and below that rock is still room.
    /// </summary>
    private bool IsWideRavine()
    {
        int overhangs = banks.Count(bank => getColumn(bank.X, bank.Z) is { IsWet: true } column
            && getColumn(bank.X + bank.ToLandX, bank.Z + bank.ToLandZ) is { IsWet: false } land
            && land.Ground > column.Water + OverhangHeight
            && isFree(bank.X + bank.ToLandX, column.Water, bank.Z + bank.ToLandZ));
        return overhangs >= SmallestOverhang * banks.Count;
    }

    /// <summary>Fallen branches and logs that got stuck in one place. The water finds its way below the rock.</summary>
    private void AddJumble()
    {
        const int reach = 5;
        Bank middle = ChooseBank(banks);
        List<Bank> near = banks.FindAll(bank => Math.Abs(bank.X - middle.X) <= reach && Math.Abs(bank.Z - middle.Z) <= reach);
        int logs = 1 + (int)(nextRandom() * 1.99f);
        int branches = 4 + (int)(nextRandom() * 3.99f);
        for (int attempt = 0; attempt < LogAttempts; attempt++)
        {
            Bank bank = ChooseBank(near);
            if (Wood.Count < logs && attempt < LogAttempts / 2)
            {
                AddDriftLog(bank);
            }
            else if (Branches.Count < branches)
            {
                AddBranch(SunkenWood.PlanBranch(bank.X, bank.Z, getColumn, nextRandom), needsWay: false);
            }
        }

        HasJumble = Wood.Count + Branches.Count > 0;
    }

    /// <summary>Logs that slid into still or wide water, and flooded stumps.</summary>
    private void AddLogs(List<Bank> places, int count)
    {
        bool isStump = nextRandom() < StumpShare;
        for (int attempt = 0; attempt < 2 * LogAttempts && Wood.Count < count; attempt++)
        {
            // Few places have room for a log. If there is none, a stump is fine too.
            isStump |= attempt == LogAttempts;
            Bank bank = ChooseBank(places);
            if (water.GetWidth(bank.X, bank.Z, NarrowWater) < NarrowWater)
            {
                continue;
            }

            // A log does not have to lie straight. It may point up to 40 degrees to each side.
            int inwards = (int)(nextRandom() * 2.99f);
            double angle = Math.Atan2(-bank.ToLandZ, -bank.ToLandX) + (nextRandom() - 0.5) * 1.4;
            (int stumpX, int stumpZ) = (bank.X - inwards * bank.ToLandX, bank.Z - inwards * bank.ToLandZ);
            List<ShapeBlock>? shape = !isStump
                ? SunkenWood.PlanLog(bank.X + bank.ToLandX, bank.Z + bank.ToLandZ, angle, getColumn, nextRandom)
                : MayHaveStump(stumpX, stumpZ) ? SunkenWood.PlanStump(stumpX, stumpZ, getColumn, nextRandom) : null;
            if (shape != null && Fits(shape) && KeepsWood(shape))
            {
                Wood.Add(new WoodInWater(shape, isStump, bank.ToLandX != 0));
                Take(shape, coversWater: water.IsRunning);
                isStump = !isStump;
            }
        }
    }

    /// <summary>False beside another stump, and where no tree could have grown: in a ravine, or in the narrow arm of a lake.</summary>
    private bool MayHaveStump(int x, int z)
    {
        // Away from the border of the chunk, so that the next chunk can not put its stump beside this one.
        const int toBorder = StumpDistance / 2;
        bool isInside = x >= startX + toBorder && x < startX + 32 - toBorder && z >= startZ + toBorder && z < startZ + 32 - toBorder;
        if (water.Kind != WaterKind.Pond && (!isInside || water.GetWidth(x, z, WideRiver) < WideRiver))
        {
            return false;
        }

        bool isBesideStump = Wood.Exists(wood => wood.IsStump
            && wood.Shape.Exists(block => Math.Abs(block.X - x) < StumpDistance && Math.Abs(block.Z - z) < StumpDistance));
        return !isBesideStump && !IsInRavine(x, z);
    }

    /// <summary>The banks in this chunk, or all banks of a pond that belongs to it.</summary>
    private static List<Bank> FindBanks(WaterBody water, int startX, int startZ)
    {
        List<Bank> banks = new List<Bank>();
        if (!water.BelongsTo(startX, startZ))
        {
            return banks;
        }

        // The order of a hash set is not guaranteed, and the same world must always come out the same.
        // A pond is never larger than a chunk, so it ends within two of them.
        bool isPond = water.Kind == WaterKind.Pond;
        int firstZ = isPond ? startZ - 32 : startZ;
        int size = isPond ? 64 : 32;
        for (int x = startX; x < startX + size; x++)
        {
            for (int z = firstZ; z < startZ + size; z++)
            {
                if (!water.Columns.Contains((x, z)))
                {
                    continue;
                }

                foreach ((int stepX, int stepZ) in WaterBody.Sides)
                {
                    if (!water.Columns.Contains((x + stepX, z + stepZ)))
                    {
                        banks.Add(new Bank(x, z, stepX, stepZ));
                    }
                }
            }
        }

        return banks;
    }
}
