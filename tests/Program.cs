using System;
using System.Collections.Generic;
using System.Linq;
using Wildwood;

// Small self-check for SpanSearch and RockFormation. Run it with: dotnet run --project tests
// It stops with an error at the first check that fails.

// With these words behind the command, it lists the places where monoliths may stand instead:
// dotnet run --project tests -- monoliths <world seed> <x> <z> <distance in blocks>
if (args.Length == 5 && args[0] == "monoliths")
{
    PrintMonolithCandidates(long.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]));
    return;
}

// The same for the regions that may get a colossal monolith. With "testing" at the end, it lists the
// regions of the testing mode: dotnet run --project tests -- colossal <seed> <x> <z> <distance> testing
if (args.Length >= 5 && args[0] == "colossal")
{
    bool isTesting = args.Length > 5 && args[5] == "testing";
    PrintColossalRegions(long.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]), isTesting);
    return;
}

// Only the dens, which takes a few seconds: dotnet run --project tests -- dens
if (args.Length == 1 && args[0] == "dens")
{
    CheckDens();
    return;
}

// Water surface used in all river tests.
const int WaterSurface = 109;

// Flat ground: there is nothing to bridge.
Span? flat = SpanSearch.FindAcrossRiver(offset => Dry(110), thickness: 1);
Check(flat == null, "flat ground must not get a log");

// ---------------------------------------------------------------- Rivers

// Narrow river: 5 blocks of water, banks one block above the water. The log sinks into the banks.
Span? narrowRiver = SpanSearch.FindAcrossRiver(offset => River(offset, halfWidth: 2, bankHeight: 110), thickness: 2);
Check(narrowRiver != null, "a narrow river must get a log");
Check(narrowRiver!.Value.LogBottom == 110, "the log must be sunk one block into the banks");
Check(narrowRiver.Value.FirstOffset == -6, "the log must overlap the first bank by 4");
Check(narrowRiver.Value.LastOffset == 6, "the log must overlap the last bank by 4");

// Banks as high as the water: the log can't sink, because it would lie in the water.
Span? flatBanks = SpanSearch.FindAcrossRiver(offset => River(offset, halfWidth: 2, bankHeight: WaterSurface), thickness: 2);
Check(flatBanks != null, "a river with flat banks must get a log");
Check(flatBanks!.Value.LogBottom == WaterSurface + 1, "the log must lie directly above the water");

// Wide river with low banks. The log blocks boats, and that is allowed.
Span? wideRiver = SpanSearch.FindAcrossRiver(offset => River(offset, halfWidth: 8, bankHeight: 110), thickness: 2);
Check(wideRiver != null, "a wide river with low banks must get a log");

// Too wide for one tree.
Span? tooWideRiver = SpanSearch.FindAcrossRiver(offset => River(offset, halfWidth: 14, bankHeight: 110), thickness: 2);
Check(tooWideRiver == null, "a river wider than the longest log must stay empty");

// Banks that differ by one block work. A thick log sinks one block here and two blocks there.
Span? slightlyUneven = SpanSearch.FindAcrossRiver(offset => River(offset, halfWidth: 2, bankHeight: offset < 0 ? 110 : 111), thickness: 2);
Check(slightlyUneven != null, "banks that differ by one block must get a log");

// Banks that differ by a lot do not work.
Span? veryUneven = SpanSearch.FindAcrossRiver(offset => River(offset, halfWidth: 2, bankHeight: offset < 0 ? 110 : 116), thickness: 2);
Check(veryUneven == null, "very uneven banks must not get a log");

// A single block of water in a shallow dent is a puddle.
Span? puddle = SpanSearch.FindAcrossRiver(offset => offset == 0 ? Water() : Dry(Math.Abs(offset) <= 3 ? 108 : 110), thickness: 1);
Check(puddle == null, "a puddle must not get a log");

// ---------------------------------------------------------------- Ravines

// 60 blocks deep, once dry and once with a river at the bottom. The log lies at the rim.
Span? dryRavine = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 8 ? 106 : 166), thickness: 2);
Check(dryRavine != null, "a deep dry ravine must get a log");
Check(dryRavine!.Value.LogBottom == 166, "the log must be sunk into the rim, not lie near the bottom");
Span? wetRavine = SpanSearch.FindAcrossRavine(offset => River(offset, halfWidth: 8, bankHeight: 166), thickness: 2);
Check(wetRavine == dryRavine, "water at the bottom of a ravine must not change the log");

// 33 blocks wide. That needs a log of 41 blocks, which only a thick one may have.
Func<int, SpanColumn?> wideRavine = offset => Dry(Math.Abs(offset) <= 16 ? 120 : 150);
Span? wideThick = SpanSearch.FindAcrossRavine(wideRavine, thickness: 2);
Check(wideThick is { FirstOffset: -20, LastOffset: 20 }, "a wide ravine must get a long thick log");
Check(SpanSearch.FindAcrossRavine(wideRavine, thickness: 1) == null, "a thin log must not be that long");
Span? tooWideRavine = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 19 ? 120 : 150), thickness: 2);
Check(tooWideRavine == null, "a ravine that needs a log of 47 blocks must stay empty");

// Sides of very different height: the log lies on the lower side and must not run into the higher one.
Span? oneHighSide = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 8 ? 106 : offset < 0 ? 130 : 160), thickness: 2);
Check(oneHighSide == null, "a log must not run into a cliff");

// A small dent in the rim is fine: the log only has to reach further inland.
Span? dentedRim = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 8 ? 106 : offset == 11 ? 148 : 150), thickness: 2);
Check(dentedRim is { LastOffset: 14 }, "the log must end behind the dent in the rim");

// An unstable rim: only 3 blocks wide, with another drop or a cave (0) behind it.
Span? unstableRim = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 8 ? 106 : offset > 11 ? 0 : 150), thickness: 2);
Check(unstableRim == null, "a log must not end on an unstable rim");

// The rim is wide enough, but there is a drop beside the log.
Span? rimBesideDrop = SpanSearch.FindAcrossRavine(offset => offset > 8 ? new SpanColumn(150, 150, 120, -1) : Dry(offset >= -8 ? 106 : 150), thickness: 2);
Check(rimBesideDrop == null, "a ravine log must not lie right next to a ledge");

// A slope without any flat rim.
Span? valley = SpanSearch.FindAcrossRavine(offset => Dry(100 + 2 * Math.Abs(offset)), thickness: 2);
Check(valley == null, "a valley without rims must not get a log");

// ---------------------------------------------------------------- Distance between bridges

BridgeMemory bridges = new BridgeMemory();
bridges.Remember(1000, 1000);
Check(bridges.HasBridgeNear(1080, 1080, distance: 120), "a bridge 113 blocks away is near");
Check(!bridges.HasBridgeNear(1090, 1090, distance: 120), "a bridge 127 blocks away is not near");
for (int number = 1; number <= 500; number++)
{
    bridges.Remember(1000 + number * 1000, 0);
}

Check(!bridges.HasBridgeNear(1000, 1000, distance: 120), "the oldest bridge must be forgotten");
Check(bridges.HasBridgeNear(501000, 0, distance: 120), "the newest bridge must be remembered");

// ---------------------------------------------------------------- Small gaps

// Deep gap, 6 deep and 9 wide.
Span? deepGap = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 4 ? 103 : 110), thickness: 2);
Check(deepGap != null, "a deep gap must get a log");
Check(deepGap!.Value.LogBottom == 110, "the log must be sunk into the rim of the gap");

// Shallow gap, 3 deep.
Span? shallowGap = SpanSearch.FindAcrossRavine(offset => Dry(Math.Abs(offset) <= 4 ? 107 : 110), thickness: 2);
Check(shallowGap == null, "a shallow dry gap must not get a log");

// A gap that is deep only in its middle and shallow everywhere else.
Span? mostlyShallow = SpanSearch.FindAcrossRavine(offset => Dry(offset == 0 ? 100 : Math.Abs(offset) <= 5 ? 108 : 110), thickness: 2);
Check(mostlyShallow == null, "a gap that is mostly shallow must not get a log");

// ---------------------------------------------------------------- Firm banks

// The bank is only 2 blocks wide, then the ground drops away.
Span? thinBank = SpanSearch.FindAcrossRiver(offset => offset > 4 ? Dry(100) : River(offset, halfWidth: 2, bankHeight: 110), thickness: 2);
Check(thinBank == null, "a log must not end on a narrow rim");

// The log would lie along a ledge: the ground below it is fine, but beside it there is a drop.
Span? alongLedge = SpanSearch.FindAcrossRiver(offset => offset <= 2 ? River(offset, 2, 110) : new SpanColumn(110, 110, 100, -1), thickness: 2);
Check(alongLedge == null, "a log must not lie right next to a ledge");

// Only the first 2 blocks of the bank are next to a drop, so the log reaches further inland.
Span? ledgeNearWater = SpanSearch.FindAcrossRiver(offset => offset is 3 or 4 ? new SpanColumn(110, 110, 100, -1) : River(offset, 2, 110), thickness: 2);
Check(ledgeNearWater != null, "a log may reach past a crumbled bank");
Check(ledgeNearWater!.Value.LastOffset == 7, "the last 3 blocks of the log must have firm ground beside them");

// Only one half of a thick log would be carried by the last bank.
Span? halfCarried = SpanSearch.FindAcrossRiver(offset => offset <= 2 ? River(offset, 2, 110) : new SpanColumn(100, 110, 100, -1), thickness: 2);
Check(halfCarried == null, "both halves of a thick log must be carried");

// Forbidden steps (null) stop the search.
Span? blocked = SpanSearch.FindAcrossRiver(offset => offset == 3 ? null : River(offset, halfWidth: 2, bankHeight: 110), thickness: 2);
Check(blocked == null, "a log must not enter a forbidden place");

// The search must never look further than the directly neighbouring chunks.
int furthestOffset = 0;
SpanSearch.FindAcrossRiver(offset =>
{
    furthestOffset = Math.Max(furthestOffset, Math.Abs(offset));
    return River(offset, halfWidth: 23, bankHeight: 110);
}, thickness: 2);
Check(furthestOffset <= 32, "the search must stay within 32 blocks");

// ---------------------------------------------------------------- Rock walls

// The largest wall, in several directions, with a simple wave instead of the game's noise.
Func<double, double, double> wave = (x, z) => 0.5 + 0.5 * Math.Sin(x * 0.7) * Math.Cos(z * 0.6);
for (double angle = 0.0; angle < Math.PI; angle += 0.3)
{
    RockFormation wall = new RockFormation(0, 0, angle, HalfLength: 15.0, HalfThickness: 3.0, Height: 14.0);
    int highestRock = 0;
    for (int x = -60; x <= 60; x++)
    {
        for (int z = -60; z <= 60; z++)
        {
            int height = wall.GetHeight(x, z, wave);
            highestRock = Math.Max(highestRock, height);

            // Only the directly neighbouring chunks help to build a wall, so it must end before that.
            bool isFarAway = Math.Abs(x) > 30 || Math.Abs(z) > 30;
            Check(height == 0 || !isFarAway, "a rock wall must stay within 30 blocks of its middle");
        }
    }

    Check(highestRock >= 8 && highestRock <= 14, "a large rock wall must be 8 to 14 blocks high");
}

// ---------------------------------------------------------------- Uprooted trees

// Fixed seed, so that every test run uses the same random numbers.
Random treeRandom = new Random(1);
Func<float> nextTreeNumber = () => (float)treeRandom.NextDouble();
foreach (int thickness in new[] { 1, 2 })
{
    for (int length = thickness == 1 ? 4 : 8; length <= 13; length++)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            var pieces = UprootedTree.BreakTrunk(length, thickness, nextTreeNumber);
            TrunkPiece rest = pieces[1];
            int gap = rest.Along - pieces[0].Length;
            Check(gap is 1 or 2, "the gap in a broken trunk must be 1 or 2 blocks");
            Check(rest.Length >= 2, "the rest of a broken trunk must be at least 2 blocks long");
            Check(rest.Along + rest.Length == length, "a broken trunk must not get longer");
        }

        // The stump must keep 2 to 4 free blocks to the log.
        foreach (StumpSpot spot in UprootedTree.GetStumpSpots(length, thickness))
        {
            int freeBlocks = spot.Along < 0 ? -spot.Along - thickness : spot.Along - length;
            Check(freeBlocks >= 2 && freeBlocks <= 4, "a stump must be 2 to 4 blocks away from its log");
        }
    }
}

// A stump with roots may use the blocks -32 to 63: its own chunk and one neighbour on each side.
Check(UprootedTree.IsStumpInReach(-30, 2, 32), "a stump with 2 blocks of roots just fits at the start");
Check(!UprootedTree.IsStumpInReach(-31, 2, 32), "roots must not reach past the neighbour at the start");
Check(UprootedTree.IsStumpInReach(60, 2, 32), "a stump with 2 blocks of roots just fits at the end");
Check(!UprootedTree.IsStumpInReach(61, 2, 32), "roots must not reach past the neighbour at the end");

// ---------------------------------------------------------------- Root plates

// The three kinds of trunks: thin, thick, and thick but sunk one block into the ground.
foreach ((int thickness, int trunkBottom) in new[] { (1, 0), (2, 0), (2, -1) })
{
    for (int plateSeed = 0; plateSeed < 200; plateSeed++)
    {
        Random plateRandom = new Random(plateSeed);
        var plate = RootPlate.Create(thickness, trunkBottom, () => (float)plateRandom.NextDouble());

        // Collect every small cube of the plate, and whether it is soil.
        var isSoilByCube = new Dictionary<(int Across, int Up, int Back), bool>();
        foreach (PlateBlock block in plate)
        {
            Check(block.Boxes.Count <= 24, "a root block must not have too many boxes");
            int cubesInBlock = 0;
            int soilInBlock = 0;
            foreach (PlateBox box in block.Boxes)
            {
                Check(box.Across2 <= 16 && box.Up2 <= 16 && box.Back2 <= 16, "a box must stay inside its block");
                for (int across = box.Across1; across < box.Across2; across++)
                {
                    for (int up = box.Up1; up < box.Up2; up++)
                    {
                        for (int back = box.Back1; back < box.Back2; back++)
                        {
                            var cube = (block.Across * 16 + across, block.Up * 16 + up, block.Back * 16 + back);
                            Check(isSoilByCube.TryAdd(cube, box.IsSoil), "boxes must not overlap");
                            soilInBlock += box.IsSoil ? 1 : 0;
                            cubesInBlock++;
                        }
                    }
                }
            }

            Check(cubesInBlock >= 16 * 16 * 16 / 4, "a root block must be filled to at least a quarter");
            Check(soilInBlock < 16 * 16 * 16 / 2, "no block of the plate may look like a block of soil");
        }

        // The layer at the trunk must cover the whole end of the trunk with wood, also at its corners.
        for (int across = 0; across < thickness * 16; across++)
        {
            for (int up = 0; up < (thickness + trunkBottom) * 16; up++)
            {
                bool isFilled = isSoilByCube.TryGetValue((across, up, 0), out bool isSoilAtTrunk);
                Check(isFilled && !isSoilAtTrunk, "the roots must touch the whole end of the trunk");
            }
        }

        int soilCubes = 0;
        foreach (bool isSoil in isSoilByCube.Values)
        {
            soilCubes += isSoil ? 1 : 0;
        }

        Check(soilCubes < isSoilByCube.Count * 0.4, "a root plate must be mostly wood");

        // Walk through the plate from the trunk. Everything must be reached, or it would float.
        var openCubes = new Queue<(int Across, int Up, int Back)>();
        var reachedCubes = new HashSet<(int Across, int Up, int Back)>();
        var firstCube = (thickness * 8, 0, 0);
        Check(isSoilByCube.ContainsKey(firstCube), "the crown must stand on the ground behind the trunk");
        openCubes.Enqueue(firstCube);
        reachedCubes.Add(firstCube);
        while (openCubes.Count > 0)
        {
            (int across, int up, int back) = openCubes.Dequeue();
            var neighbours = new[]
            {
                (across + 1, up, back), (across - 1, up, back), (across, up + 1, back),
                (across, up - 1, back), (across, up, back + 1), (across, up, back - 1),
            };
            foreach (var neighbour in neighbours)
            {
                if (isSoilByCube.ContainsKey(neighbour) && reachedCubes.Add(neighbour))
                {
                    openCubes.Enqueue(neighbour);
                }
            }
        }

        Check(reachedCubes.Count == isSoilByCube.Count, "no part of a root plate may float");
    }
}

// ---------------------------------------------------------------- Moss around boulders

// One boulder of 2 x 2 columns in the middle of the chunk, tried with many seeds.
int[] boulder = { 16 * 32 + 16, 16 * 32 + 17, 17 * 32 + 16, 17 * 32 + 17 };
int mossyBoulders = 0;
for (int chunkSeed = 0; chunkSeed < 3000; chunkSeed++)
{
    float[] strengths = BoulderMoss.GetStrengths(boulder, chunkSeed);
    bool isMossy = strengths[16 * 32 + 15] > 0f;
    if (!isMossy)
    {
        continue;
    }

    mossyBoulders++;
    Check(strengths[16 * 32 + 15] > strengths[16 * 32 + 13], "moss must get thinner away from the boulder");
    Check(strengths[16 * 32 + 11] == 0f, "moss must end 4 blocks away from the boulder");
}

Check(mossyBoulders > 800 && mossyBoulders < 1200, "about a third of all boulders must have moss around them");

// Rock at the border of the chunk belongs to a rock wall, so it never gets moss on the ground.
for (int chunkSeed = 0; chunkSeed < 100; chunkSeed++)
{
    float[] strengths = BoulderMoss.GetStrengths(new[] { 5, 6 }, chunkSeed);
    Check(Array.TrueForAll(strengths, strength => strength == 0f), "rock walls must not get moss on the ground");
}

// Mushrooms: only at about one in 6 boulders, and directly beside the rock.
int bouldersWithMushrooms = 0;
for (int chunkSeed = 0; chunkSeed < 3000; chunkSeed++)
{
    foreach (int spot in BoulderMoss.GetMushroomSpots(boulder, chunkSeed))
    {
        bouldersWithMushrooms++;
        Check(Array.IndexOf(boulder, spot) < 0, "mushrooms must not stand inside the boulder");
        bool isBeside = Array.Exists(boulder, column => Math.Abs(column - spot) is 1 or 32);
        Check(isBeside, "mushrooms must stand directly beside the boulder");
    }
}

Check(bouldersWithMushrooms > 400 && bouldersWithMushrooms < 600, "about one in 6 boulders must have mushrooms");

// ---------------------------------------------------------------- Kinds of forest

Check(ForestKind.IsConifer("pine") && ForestKind.IsConifer("baldcypress"), "pine and cypress are conifers");
Check(!ForestKind.IsConifer("oak") && !ForestKind.IsConifer("aged"), "oak and dead wood are not conifers");

// Conifers in the west and in the middle, leafy trees in the east.
TrunkCounts[,] nearbyTrunks = new TrunkCounts[3, 3];
for (int chunkZ = 0; chunkZ < 3; chunkZ++)
{
    nearbyTrunks[0, chunkZ] = new TrunkCounts(10, 0);
    nearbyTrunks[1, chunkZ] = new TrunkCounts(10, 0);
    nearbyTrunks[2, chunkZ] = new TrunkCounts(0, 10);
}

float lastShare = 1f;
for (int localX = 0; localX < 32; localX++)
{
    float share = ForestKind.GetConiferShare(nearbyTrunks, localX, 5);
    Check(share <= lastShare + 0.0001f && lastShare - share < 0.05f, "the share of conifers must change smoothly");
    lastShare = share;
}

Check(Math.Abs(lastShare - 0.5f) < 0.05f, "at the border of two chunks, the share must be in the middle");
Check(ForestKind.GetConiferShare(new TrunkCounts[3, 3], 5, 5) == 0f, "without trees, the share must be 0");

// Dens only have moss in a forest: trees around the den count, single trees and a forest far away do not.
Check(ForestKind.IsForest(nearbyTrunks, 5, 5), "10 trees per chunk are a forest");
Check(!ForestKind.IsForest(new TrunkCounts[3, 3], 5, 5), "without trees there is no forest");
Check(!ForestKind.IsForest(new TrunkCounts[3, 3] { { default, default, default }, { default, new TrunkCounts(1, 1), default }, { default, default, default } }, 16, 16), "two trees are no forest");
TrunkCounts[,] forestInWest = { { new TrunkCounts(0, 10), new TrunkCounts(0, 10), new TrunkCounts(0, 10) }, { default, default, default }, { default, default, default } };
Check(ForestKind.IsForest(forestInWest, 0, 16) && !ForestKind.IsForest(forestInWest, 31, 16), "only the side beside the forest must count as forest");

// ---------------------------------------------------------------- Monoliths

foreach (StoneStyle style in Enum.GetValues<StoneStyle>())
{
    foreach (StoneOutline outline in StoneOutlines.GetOutlines(style))
    {
        int lowestTop = int.MaxValue;
        int highestTop = 0;
        for (int shapeSeed = 0; shapeSeed < 40; shapeSeed++)
        {
            bool wantsTree = shapeSeed % 2 == 0;
            Random shapeRandom = new Random(shapeSeed);
            List<MonolithBlock> monolith = Monolith.Create(outline, wantsTree, () => (float)shapeRandom.NextDouble());
            int top = CheckMonolith(monolith, wantsTree);
            lowestTop = Math.Min(lowestTop, top);
            highestTop = Math.Max(highestTop, top);
        }

        Check(highestTop > lowestTop, "stones of one outline must have different heights");
    }
}

StoneChecks.Run();

// The places must keep their distance, and must not depend on anything but the seed.
const long DebugSeed = 319151634;
List<(int X, int Z)> sites = MonolithSites.FindNear(DebugSeed, 52064, 57824, 12000);
Check(sites.Count > 300 && sites.Count < 420, "there must be one candidate per square of 1120 blocks");
int treeCount = 0;
for (int first = 0; first < sites.Count; first++)
{
    int chunkX = sites[first].X / 32;
    int chunkZ = sites[first].Z / 32;
    Check(MonolithSites.IsCandidate(DebugSeed, chunkX, chunkZ), "a listed chunk must be a candidate");
    Check(!MonolithSites.IsCandidate(DebugSeed, chunkX + 1, chunkZ), "the chunk beside a candidate must not be one");
    treeCount += MonolithSites.HasTree(DebugSeed, chunkX, chunkZ) ? 1 : 0;
    for (int second = first + 1; second < sites.Count; second++)
    {
        double differenceX = sites[first].X - sites[second].X;
        double differenceZ = sites[first].Z - sites[second].Z;
        double distance = Math.Sqrt(differenceX * differenceX + differenceZ * differenceZ);
        Check(distance - 2 * MonolithSites.LargestShift >= 700, "monoliths must be at least 700 blocks apart");
    }
}

Check(MonolithSites.SmallestDistance >= 700, "the promised distance must be at least 700 blocks");
Check(treeCount > sites.Count * 0.4 && treeCount < sites.Count * 0.6, "about half of the monoliths must have a tree");

// ---------------------------------------------------------------- Colossal monoliths

// Only a few of each outline, because each stone has very many cells to check.
var colossalWatch = new System.Diagnostics.Stopwatch();
int colossalStones = 0;
var blockCounts = new List<int>();
var chiselledCounts = new List<int>();
foreach (StoneStyle style in Enum.GetValues<StoneStyle>())
{
    foreach (StoneOutline outline in StoneOutlines.GetOutlines(style))
    {
        for (int seed = 0; seed < 2; seed++)
        {
            colossalWatch.Start();
            ColossalShape colossal = CreateColossal(outline, seed);
            colossalWatch.Stop();
            colossalStones++;
            blockCounts.Add(colossal.Blocks.Count);
            chiselledCounts.Add(colossal.Blocks.Count(block => block.Part == MonolithPart.ChiselledRock));
            CheckColossal(colossal, $"{outline} {seed}");
        }
    }

    // The same random numbers must give the same stone, or a world would not match its seed.
    Random firstRandom = new Random(7);
    Random secondRandom = new Random(7);
    ColossalShape first = ColossalMonolith.Create(style, () => (float)firstRandom.NextDouble());
    ColossalShape second = ColossalMonolith.Create(style, () => (float)secondRandom.NextDouble());
    Check(first.Blocks.Count == second.Blocks.Count, "a colossal monolith must not change between two runs");
    Check(first.Vines.SequenceEqual(second.Vines), "the vines must not change between two runs");
}

long colossalTime = colossalWatch.ElapsedMilliseconds / colossalStones;
Console.WriteLine($"A colossal monolith takes {colossalTime} ms and has {blockCounts.Min()} to {blockCounts.Max()} blocks, {chiselledCounts.Min()} to {chiselledCounts.Max()} of them chiselled.");
Check(colossalTime < 2000, "a colossal monolith must not take long");

// ---------------------------------------------------------------- Styles of the stones

// Walk over a large area in chunks. The map must not change, and must have large areas.
var chunksByStyle = new Dictionary<StoneStyle, int>();
int samePairs = 0;
int allPairs = 0;
for (int chunkX = 0; chunkX < 3200; chunkX += 16)
{
    for (int chunkZ = 0; chunkZ < 3200; chunkZ += 16)
    {
        StoneStyle style = StoneStyles.GetStyleOfChunk(DebugSeed, chunkX, chunkZ);
        chunksByStyle[style] = chunksByStyle.GetValueOrDefault(style) + 1;

        // 512 blocks further, most places still belong to the same area.
        samePairs += style == StoneStyles.GetStyleOfChunk(DebugSeed, chunkX + 16, chunkZ) ? 1 : 0;
        allPairs++;
    }
}

Check(chunksByStyle.Count == 5, "all five styles must be somewhere");
Check(chunksByStyle.Values.Min() > allPairs * 0.08, "no style may be much rarer than the others");
Check(samePairs > allPairs * 0.8 && samePairs < allPairs * 0.97, "the areas must be about 4000 blocks wide");

// Another seed must give another map.
int samePlaces = Enumerable.Range(0, 1000).Count(place => StoneStyles.GetStyle(1, place * 5000, 0) == StoneStyles.GetStyle(2, place * 5000, 0));
Check(samePlaces < 300, "each world must have its own areas");

Check(Monolith.IsBlockName(Monolith.BlockName) && Monolith.IsBlockName("Standing stone\nThe second line of an older version"), "standing stones must be recognized by their name");
Check(!Monolith.IsBlockName(null) && !Monolith.IsBlockName("Granite"), "other blocks are no standing stones");

foreach (bool isTesting in new[] { false, true })
{
    // Count the chosen regions in a large area without squares that are cut off at its edge.
    int regionsPerSquare = isTesting ? 2 : 20;
    int chosenRegions = 0;
    for (int regionX = 0; regionX < 200; regionX++)
    {
        for (int regionZ = 0; regionZ < 200; regionZ++)
        {
            chosenRegions += ColossalSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting) ? 1 : 0;
        }
    }

    int squares = (200 / regionsPerSquare) * (200 / regionsPerSquare);
    Check(chosenRegions == squares, "each square must choose exactly one region");

    // The list must find the same regions as the question for a single one.
    List<(int RegionX, int RegionZ)> nearRegions = ColossalSites.FindRegionsNear(DebugSeed, 52064, 57824, 30000, isTesting);
    Check(nearRegions.Count > 0, "there must be regions near the spawn");
    foreach ((int regionX, int regionZ) in nearRegions)
    {
        Check(ColossalSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting), "the list must only have chosen regions");
    }

    // Two stones of normal play must never stand close together.
    if (!isTesting)
    {
        for (int first = 0; first < nearRegions.Count; first++)
        {
            for (int second = first + 1; second < nearRegions.Count; second++)
            {
                int differenceX = Math.Abs(nearRegions[first].RegionX - nearRegions[second].RegionX);
                int differenceZ = Math.Abs(nearRegions[first].RegionZ - nearRegions[second].RegionZ);
                Check(Math.Max(differenceX, differenceZ) >= 5, "colossal monoliths must keep their distance");
            }
        }
    }
}

// If every chunk has good forest, the first try wins. If its forest is missing, the next one does.
(int ChunkX, int ChunkZ)? firstTry = ColossalSites.FindCandidate(DebugSeed, 100, 110, (x, z) => true);
(int ChunkX, int ChunkZ)? nextTry = ColossalSites.FindCandidate(DebugSeed, 100, 110, (x, z) => (x, z) != firstTry);
Check(firstTry != null && nextTry != null && firstTry != nextTry, "a region must try another chunk if the first one has no forest");
Check(ColossalSites.FindCandidate(DebugSeed, 100, 110, (x, z) => false) == null, "a region without forest must have no candidate");
ColossalSites.FindCandidate(DebugSeed, 100, 110, (chunkX, chunkZ) =>
{
    // The clearing reaches into the neighbour chunks, and those must lie in the same region.
    bool isInside = chunkX % 16 is >= 1 and <= 14 && chunkZ % 16 is >= 1 and <= 14;
    Check(isInside && chunkX / 16 == 100 && chunkZ / 16 == 110, "a try must lie inside its region and not at the edge");
    return false;
});

// ---------------------------------------------------------------- Giant stumps

for (int seed = 0; seed < 60; seed++)
{
    CheckStump(CreateStump(seed), seed);
}

List<StumpBlock> firstStump = CreateStump(1).Blocks;
List<StumpBlock> sameStump = CreateStump(1).Blocks;
Check(firstStump.Count == sameStump.Count, "a giant stump must not change between two runs");
for (int number = 0; number < firstStump.Count; number++)
{
    StumpBlock same = sameStump[number];
    bool isSamePlace = (firstStump[number].X, firstStump[number].Up, firstStump[number].Z) == (same.X, same.Up, same.Z);
    Check(isSamePlace && firstStump[number].Boxes.SequenceEqual(same.Boxes), "a giant stump must not change between two runs");
}

// ---------------------------------------------------------------- Cities, fields and bridges

int warnings = 0;
HumanTraces noPeople = new HumanTraces(key => null, (message, error) => warnings++);
HumanTraces wrongTypes = new HumanTraces(key => "not a function", (message, error) => warnings++);
Check(noPeople.GetLandUse(1, 2) == HumanTraces.Wilderness && !noPeople.IsNearBridge(1, 2), "without the mods there are no people");
Check(wrongTypes.GetLandUse(1, 2) == HumanTraces.Wilderness && !wrongTypes.IsNearBridge(1, 2), "a wrong type counts as no mod");

// Each function is looked up once, and only when it is needed.
int lookUps = 0;
HumanTraces people = new HumanTraces(
    key =>
    {
        lookUps++;
        return key == "forgottencities:landuse"
            ? new Func<int, int, int>((x, z) => x < 0 ? 1 : 2)
            : new Func<int, int, int, bool>((x, z, distance) => Math.Abs(x) <= distance);
    },
    (message, error) => warnings++);
Check(lookUps == 0, "nothing may be looked up before the first question");
Check(people.GetLandUse(-5, 0) == HumanTraces.City && people.GetLandUse(5, 0) == HumanTraces.Farmland, "the answers must arrive unchanged");
Check(people.IsNearBridge(15, 0) && !people.IsNearBridge(16, 0) && lookUps == 2, "log bridges must keep a distance of 15 blocks");
Check(warnings == 0, "missing mods are no reason for a warning");

HumanTraces broken = new HumanTraces(key => new Func<int, int, int>((x, z) => throw new InvalidOperationException()), (message, error) => warnings++);
Check(broken.GetLandUse(1, 2) == HumanTraces.Wilderness && broken.GetLandUse(3, 4) == HumanTraces.Wilderness, "a broken function counts as no mod");
Check(warnings == 1, "a broken function must give one warning");

int[] keptSmall = new int[3];
int[] keptLarge = new int[3];
int[] keptLogs = new int[3];
for (int place = 0; place < 10000; place++)
{
    int randomNumber = MonolithSites.GetRandomNumber(DebugSeed, place % 100, place / 100, 600);
    for (int landUse = 0; landUse < 3; landUse++)
    {
        keptSmall[landUse] += HumanTraces.KeepsBoulder(landUse, isLarge: false, randomNumber) ? 1 : 0;
        keptLarge[landUse] += HumanTraces.KeepsBoulder(landUse, isLarge: true, randomNumber) ? 1 : 0;
        keptLogs[landUse] += HumanTraces.KeepsLogBridge(landUse, randomNumber) ? 1 : 0;
    }
}

Check(keptSmall[0] == 10000 && keptLarge[0] == 10000 && keptLogs[0] == 10000, "nothing may change in the wilderness");
Check(keptSmall[1] is > 200 and < 700 && keptSmall[2] == keptSmall[1], "almost no small boulders among people");
Check(keptLarge[1] is > 3000 and < 4000 && keptLarge[2] == keptLarge[1], "clearly fewer large boulders among people");
Check(keptLogs[1] is > 2200 and < 2800 && keptLogs[2] == 10000, "a quarter of the log bridges in cities, and all of them in fields");

foreach (bool isTesting in new[] { false, true })
{
    List<(int RegionX, int RegionZ)> stumpRegions = StumpSites.FindRegionsNear(DebugSeed, 52064, 57824, 20000, isTesting);
    Check(stumpRegions.Count > 100, "there must be about one giant stump region per 2560 x 2560 blocks");
    HashSet<(int RegionX, int RegionZ)> uniqueRegions = new HashSet<(int RegionX, int RegionZ)>(stumpRegions);
    foreach ((int regionX, int regionZ) in stumpRegions)
    {
        Check(StumpSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting), "the list must only have chosen regions");
        Check(!ColossalSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting), "a stump must not take the region of a colossal monolith");
        for (int offset = 0; offset < 9; offset++)
        {
            (int, int) neighbour = (regionX + offset % 3 - 1, regionZ + offset / 3 - 1);
            Check(offset == 4 || !uniqueRegions.Contains(neighbour), "there must be a region between two giant stumps");
        }
    }
}

(int ChunkX, int ChunkZ)? stumpSite = StumpSites.FindCandidate(DebugSeed, 100, 110, (x, z) => true);
Check(stumpSite != null && stumpSite == StumpSites.FindCandidate(DebugSeed, 100, 110, (x, z) => true), "a stump site must not change between two runs");
Check(stumpSite != firstTry, "stumps and colossal monoliths must use different random numbers");

// ---------------------------------------------------------------- Animal dens

CheckDens();

static void CheckDens()
{
    foreach (DenKind kind in DenKind.All)
    {
        int dens = 0;
        int densWithRoots = 0;
        int fallenHoles = 0;
        var differentDens = new HashSet<string>();
        var watch = new System.Diagnostics.Stopwatch();
        for (int seed = 0; seed < 90; seed++)
        {
            // Level ground, a gentle slope and a steep one, each in many directions.
            double angle = seed * 2 * Math.PI / 16;
            watch.Start();
            DenShape? den = CreateDen(kind, seed, angle, slope: seed % 3 * 0.4);
            watch.Stop();
            if (den == null)
            {
                continue;
            }

            dens++;
            densWithRoots += den.Blocks.Exists(block => block.Boxes.Exists(box => box.Material == DenShape.Root)) ? 1 : 0;
            fallenHoles += den.HasFallenHole ? 1 : 0;
            differentDens.Add(string.Join(";", den.Blocks.Select(block => $"{block.X},{block.Up},{block.Z}:{string.Join(",", block.Boxes)}")));
            CheckDen(kind, den, angle, CreateDenGround(kind, angle, seed % 3 * 0.4));
            DenShape? again = CreateDen(kind, seed, angle, slope: seed % 3 * 0.4);
            Check(again?.Blocks.Count == den.Blocks.Count, "a den must not change between two runs");
        }

        Console.WriteLine($"{dens} of 90 {kind.Name}s fit, {densWithRoots} have hanging roots and {fallenHoles} a fallen hole. One takes {watch.ElapsedMilliseconds / 90} ms.");
        Check(watch.ElapsedMilliseconds < 90 * 300, "a den must not take long");
        Check(dens > 70, $"most tries for a {kind.Name} must have a roof, but only {dens} of 90 had");
        Check(densWithRoots > 0.8 * dens, $"roots must hang into most openings of a {kind.Name}");
        Check(fallenHoles > 0 && fallenHoles < 0.8 * dens, $"only some {kind.Name}s must have a second hole");
        Check(differentDens.Count == dens, "no two dens must be the same");
    }
}

// ---------------------------------------------------------------- Ponds

int plannedPonds = 0;
for (int seed = 0; seed < 400; seed++)
{
    // Low waves, and in some worlds a cave right below the ground.
    int GetGround(int x, int z) => 100 + (int)Math.Round(0.7 * Math.Sin(x * 0.15 + seed) + 0.7 * Math.Sin(z * 0.13 + 2 * seed));
    bool IsSolid(int x, int y, int z) => y <= GetGround(x, z) && !(seed % 4 == 0 && x == 2 && z == 1 && y < 99);
    PondShape? PlanPond()
    {
        Random pondRandom = new Random(seed);
        return PondShape.TryPlan(0, 0, () => (float)pondRandom.NextDouble(), GetGround, IsSolid);
    }

    PondShape? pond = PlanPond();
    if (pond == null)
    {
        continue;
    }

    plannedPonds++;
    Check(seed % 4 != 0, "a pond must not lie above a cave");
    Check(PlanPond()!.Bottoms.Count == pond.Bottoms.Count, "a pond must not change between two runs");
    int width = 0;
    foreach (((int x, int z), int bottom) in pond.Bottoms)
    {
        width = Math.Max(width, Math.Max(Math.Abs(x), Math.Abs(z)));
        Check(pond.Water - bottom is 1 or 2, "a pond must be 1 or 2 blocks deep");
        foreach ((int stepX, int stepZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            bool isPond = pond.Bottoms.ContainsKey((x + stepX, z + stepZ));
            Check(isPond || GetGround(x + stepX, z + stepZ) >= pond.Water, "the rim of a pond must hold its water");
        }
    }

    Check(width < PondShape.Reach && pond.Bottoms.Count is >= 20 and <= 130, "a pond must have the right size");
}

Check(plannedPonds > 60, $"level ground must have room for ponds, but only {plannedPonds} of 400 fit");
Check(PondShape.TryPlan(0, 0, () => 0.5f, (x, z) => 100 + x, (x, y, z) => y <= 100 + x) == null, "a steep slope must have no pond");
Check(PondShape.TryPlan(0, 0, () => 0.5f, (x, z) => x == 3 ? -1 : 100, (x, y, z) => y <= 100) == null, "a pond must not touch a building");

// ---------------------------------------------------------------- Logs across water, and all that lies in it

WaterChecks.Run(DebugSeed);

// ---------------------------------------------------------------- Magical places

HashSet<(int X, int Z)> creek = new HashSet<(int X, int Z)>();
for (int x = -20; x <= 20; x++)
{
    creek.Add((x, 0));
    creek.Add((x, 1));
}

Check(MagicalPlan.KeepsWaterConnected(creek, (x, z) => x * x + (z - 9) * (z - 9) <= 64), "a stone beside a creek must be allowed");
Check(!MagicalPlan.KeepsWaterConnected(creek, (x, z) => x * x + z * z <= 64), "a stone must not dam a creek");

int plansWithPond = 0;
int plansWithTree = 0;
for (int seed = 0; seed < 20; seed++)
{
    Random planRandom = new Random(seed);
    ColossalShape colossal = ColossalMonolith.Create((StoneStyle)(seed % 5),() => (float)planRandom.NextDouble());
    bool hasCreek = seed % 4 == 3;
    int GetGround(int x, int z) => hasCreek && z is >= 9 and <= 12
        ? 98
        : 100 + (int)Math.Round(0.6 * Math.Sin(x * 0.09 + seed) + 0.6 * Math.Sin(z * 0.08 + 2 * seed)) + (hasCreek ? 1 : 0);
    WaterColumn? GetColumn(int x, int z) => new WaterColumn(GetGround(x, z), hasCreek && z is >= 9 and <= 12 ? 99 : -1);
    bool IsGround(int x, int y, int z) => y <= GetGround(x, z);
    int foot = 99;
    HashSet<(int X, int Y, int Z)> stone = colossal.Blocks.Select(block => (block.X, foot + 1 + block.Up, block.Z)).ToHashSet();
    MagicalPlan Plan()
    {
        Random random = new Random(seed + 1000);
        return MagicalPlan.PlanColossal(0, 0, colossal.EntranceAngle, stone, GetColumn, (_, _) => true, IsGround, () => (float)random.NextDouble());
    }

    MagicalPlan plan = Plan();
    string name = $"The place around the colossal stone {seed}";
    plansWithPond += plan.Ponds.Count > 0 ? 1 : 0;
    plansWithTree += plan.Tree != null ? 1 : 0;
    Check(hasCreek || plan.Ponds.Count > 0 || plan.Tree != null, $"{name} must have water or an ancient tree");
    Check(!hasCreek || plan.Ponds.Count == 0, $"{name} must keep its creek and get no new pond");

    HashSet<(int X, int Z)> pondColumns = new HashSet<(int X, int Z)>();
    foreach (PondShape pond in plan.Ponds)
    {
        Check(pond.Bottoms.Keys.All(pondColumns.Add), $"{name} must not have ponds that touch");
        CheckPondIsClosed(pond, IsGround);
        Check(pond.Bottoms.Keys.All(column => !stone.Contains((column.X, pond.Water, column.Z)) && !StoneRoots.IsWay(colossal.EntranceAngle, column.X, column.Z)), $"{name} must have no pond below the stone or on the way to it");
    }

    int GetLand(int x, int z)
    {
        PondShape? pond = plan.Ponds.Find(pond => pond.Bottoms.ContainsKey((x, z)));
        return pond == null ? GetGround(x, z) : pond.Bottoms[(x, z)];
    }

    // The roots support the foot and don't climb.
    Check(plan.Roots.Count > 100, $"{name} must have thick roots");
    Check(plan.Roots.TrueForAll(block => !stone.Contains((block.X, block.Y, block.Z))), $"{name} must not have roots inside of the stone");
    Check(plan.Roots.TrueForAll(block => block.Y <= GetLand(block.X, block.Z) + StoneRoots.LargestHeight), $"{name} must not have roots that climb the stone");
    int touching = plan.Roots.Count(block => new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Any(side => stone.Contains((block.X + side.Item1, block.Y, block.Z + side.Item2))));
    Check(touching >= 8, $"{name} must have roots that lean against the stone");
    CheckIsCarried(plan.Roots, (x, y, z) => y <= GetLand(x, z) || stone.Contains((x, y, z)), name + " (roots)");

    HashSet<(int X, int Y, int Z)> taken = new HashSet<(int X, int Y, int Z)>(stone);
    Check(plan.Roots.TrueForAll(block => taken.Add((block.X, block.Y, block.Z))), $"{name} has a root twice");
    List<ShapeBlock> loose = plan.Boulders.SelectMany(boulder => boulder).ToList();
    if (plan.Tree != null)
    {
        // Its roots may also lie on those of the stone.
        HashSet<(int X, int Y, int Z)> carrying = new HashSet<(int X, int Y, int Z)>(taken);
        CheckAncientTree(plan.Tree, (x, y, z) => y <= GetLand(x, z) || carrying.Contains((x, y, z)), name);
        Check(plan.Tree.Wood.TrueForAll(block => taken.Add((block.X, block.Y, block.Z))), $"{name} must not have a tree inside of the stone or its roots");
    }

    Check(loose.TrueForAll(block => taken.Add((block.X, block.Y, block.Z))), $"{name} must not have boulders inside of something else");
    Check(plan.Boulders.Count >= 4, $"{name} must have some boulders");
    foreach (List<ShapeBlock> stones in plan.Boulders)
    {
        CheckIsCarried(stones,(x, y, z) => y <= GetLand(x, z), name + " (boulder)");
    }

    foreach (ShapeBlock block in plan.Roots.Concat(loose))
    {
        Check(!StoneRoots.IsWay(colossal.EntranceAngle, block.X, block.Z), $"{name} must keep the entrance free");
        Check(Math.Max(Math.Abs(block.X), Math.Abs(block.Z)) <= MagicalPlan.ColossalReach, $"{name} must stay in its chunks");
    }

    Check(seed > 3 || Plan().Roots.Count == plan.Roots.Count && Plan().Boulders.Count == plan.Boulders.Count, $"{name} must not change between two runs");
}

Console.WriteLine($"Of 20 colossal places, 5 have a creek, {plansWithPond} have new ponds and {plansWithTree} have an ancient tree.");
Check(plansWithPond >= 5 && plansWithTree >= 8, "all three settings of colossal stones must be common");

int pondsWithTree = 0;
int pondsWithStump = 0;
int magicalPonds = 0;
for (int seed = 0; seed < 150; seed++)
{
    Random pondRandom = new Random(seed);
    float Next() => (float)pondRandom.NextDouble();
    int GetGround(int x, int z) => 100 + (int)Math.Round(0.6 * Math.Sin(x * 0.12 + seed) + 0.6 * Math.Sin(z * 0.1 + 2 * seed));
    PondShape? pond = PondShape.TryPlan(0, 0, Next, GetGround, (x, y, z) => y <= GetGround(x, z), 4.4);
    if (pond == null)
    {
        continue;
    }

    magicalPonds++;
    WaterColumn? GetColumn(int x, int z) => pond.Bottoms.TryGetValue((x, z), out int bottom) ? new WaterColumn(bottom, pond.Water) : new WaterColumn(GetGround(x, z), -1);
    int GetLand(int x, int z) => GetColumn(x, z)!.Value.Ground;
    MagicalPlan plan = MagicalPlan.PlanPond(pond, GetColumn, Next);
    string name = $"The magical pond {seed}";
    pondsWithTree += plan.Tree != null ? 1 : 0;
    pondsWithStump += plan.Roots.Count > 0 ? 1 : 0;
    Check(plan.Boulders.Count >= 2, $"{name} must have small boulders");
    HashSet<(int X, int Y, int Z)> taken = new HashSet<(int X, int Y, int Z)>();
    foreach (List<ShapeBlock> thing in plan.Boulders.Append(plan.Roots).Append(plan.Tree?.Wood ?? new List<ShapeBlock>()))
    {
        Check(thing.TrueForAll(block => taken.Add((block.X, block.Y, block.Z))), $"{name} must not have two things in one place");
        CheckIsCarried(thing, (x, y, z) => y <= GetLand(x, z), name);
    }

    // Everything has to stay in the 3 x 3 chunks around, and the pond lies 9 blocks inside of its own.
    Check(taken.All(block => Math.Max(Math.Abs(block.X), Math.Abs(block.Z)) <= 32), $"{name} must stay in its chunks");
}

Console.WriteLine($"Of {magicalPonds} magical ponds, {pondsWithTree} have a leaning tree and {pondsWithStump} a flooded stump.");
Check(magicalPonds > 20 && pondsWithTree > magicalPonds / 5 && pondsWithStump > magicalPonds / 8, "magical ponds must differ");
MagicPondChecks.Run(CheckIsCarried);

// One candidate for each square, everywhere. Small monoliths have squares of 35 chunks.
int magicalCandidates = 0;
int mediumCandidates = 0;
for (int chunk = 0; chunk < 240 * 240; chunk++)
{
    magicalCandidates += MagicalPondSites.IsCandidate(DebugSeed, chunk % 240, chunk / 240) ? 1 : 0;
    mediumCandidates += HollowTrunkSites.IsMediumCandidate(DebugSeed, chunk % 240, chunk / 240) ? 1 : 0;
}

Check(magicalCandidates == 22 * 22, "every square must have exactly one candidate for a magical pond");
Check(mediumCandidates is > 620 and < 820, "about 1 chunk in 80 must look for a place for a medium trunk");

// ---------------------------------------------------------------- Hollow trunks

int giantRegions = 0;
int regionsWithStump = 0;
foreach (bool isTesting in new[] { false, true })
{
    for (int region = 0; region < 90 * 90; region++)
    {
        (int regionX, int regionZ) = (region % 90, region / 90);
        bool isTrunk = HollowTrunkSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting);
        bool isStump = StumpSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting);
        giantRegions += isTrunk ? 1 : 0;
        regionsWithStump += isStump ? 1 : 0;
        Check(!isTrunk || (!isStump && !ColossalSites.IsChosenRegion(DebugSeed, regionX, regionZ, isTesting)), "a giant trunk must have a region of its own");
    }
}

Check(giantRegions == regionsWithStump, "giant trunks must have as many places as giant stumps");
CheckShareOfPlaces("colossal monoliths", ColossalSites.IsChosenRegion, ColossalSites.FindRegionsNear);
CheckShareOfPlaces("giant stumps", StumpSites.IsChosenRegion, StumpSites.FindRegionsNear);
CheckShareOfPlaces("giant trunks", HollowTrunkSites.IsChosenRegion, HollowTrunkSites.FindRegionsNear);

int stumpsWithTrunk = 0;
int usedStumpsWithTrunk = 0;
for (int chunk = 0; chunk < 200 * 200; chunk++)
{
    (int chunkX, int chunkZ) = (chunk % 200, chunk / 200);

    // Up to 0.11.0, it was one stump in 3 by this number.
    bool hadTrunk = MonolithSites.GetRandomNumber(DebugSeed, chunkX, chunkZ, 722) % 3 == 0;
    bool hasTrunk = HollowTrunkSites.HasStumpWithTrunk(DebugSeed, chunkX, chunkZ, 0.5);
    Check(HollowTrunkSites.HasStumpWithTrunk(DebugSeed, chunkX, chunkZ, 1) == hadTrunk, "with a share of 1, the same stumps must have a trunk as before");
    Check(!HollowTrunkSites.HasStumpWithTrunk(DebugSeed, chunkX, chunkZ, 0), "with a share of 0, no stump may have a trunk");
    Check(hadTrunk || !hasTrunk, "a smaller share must not add trunks beside stumps");
    stumpsWithTrunk += hadTrunk ? 1 : 0;
    usedStumpsWithTrunk += hasTrunk ? 1 : 0;
}

Check(usedStumpsWithTrunk > 0.45 * stumpsWithTrunk && usedStumpsWithTrunk < 0.55 * stumpsWithTrunk, "about half of the trunks beside stumps must be left");
TrunkChecks.Run();
foreach (TrunkSize size in TrunkSize.All)
{
    int laid = 0;
    for (int seed = 0; seed < (size == TrunkSize.Giant ? 16 : 40); seed++)
    {
        Random trunkRandom = new Random(seed);
        double angle = trunkRandom.NextDouble() * 2 * Math.PI;
        double length = size.ShortestLength + trunkRandom.NextDouble() * (size.LongestLength - size.ShortestLength);
        double slope = 0.12 * trunkRandom.NextDouble();
        int? GetGround(int x, int z) => 100 + (int)Math.Round(slope * x + 0.4 * Math.Sin(z * 0.2 + seed));
        HollowTrunk? trunk = HollowTrunk.TryPlan(size, 0.5, 0.5, angle, length, GetGround, () => (float)trunkRandom.NextDouble());
        Check(HollowTrunk.Fits(size, 0.5, 0.5, angle, length, GetGround) == (trunk != null), "both checks of the ground must agree");
        if (trunk != null)
        {
            laid++;
            CheckHollowTrunk(trunk, (x, z) => GetGround(x, z)!.Value, $"The {size.Name} {seed}");
        }
    }

    Console.WriteLine($"{size.Name}: {laid} fit on gentle slopes.");
    Check(laid > 10, $"{size.Name}: gentle slopes must have room for it");
    Check(!HollowTrunk.Fits(size, 0.5, 0.5, 0, size.ShortestLength, (x, z) => 100 + x / 2), "a hollow trunk must not lie on a steep slope");
    Check(!HollowTrunk.Fits(size, 0.5, 0.5, 0, size.ShortestLength, (x, z) => x == 3 ? null : 100), "a hollow trunk must not lie on water or buildings");
}

// ---------------------------------------------------------------- Fireflies

for (int hour = 0; hour < 24; hour++)
{
    Check(FireflyRules.IsNight(hour) == (hour >= 19 || hour < 5), "fireflies must only come at night");
}

Random fireflyRandom = new Random(1);
foreach (MagicalKind kind in Enum.GetValues<MagicalKind>())
{
    int swarms = 0;
    for (int attempt = 0; attempt < 2000; attempt++)
    {
        double chance = fireflyRandom.NextDouble();
        Check(!FireflyRules.ShouldSpawn(kind, 12f, 20f, 0, chance), "no fireflies may come by day");
        Check(!FireflyRules.ShouldSpawn(kind, 23f, 9f, 0, chance), "no fireflies may come when it is cold");
        swarms += FireflyRules.ShouldSpawn(kind, 23f, 20f, swarms, chance) ? 1 : 0;
        (int x, int z) = FireflyRules.ChooseSpot(kind, 0, 0, fireflyRandom);
        Check(x * x + z * z <= FireflyRules.GetRadius(kind) * FireflyRules.GetRadius(kind), "fireflies must stay at their place");
    }

    Check(swarms == FireflyRules.GetLimit(kind), "a place must fill up to its limit and not further");
}

Check(FireflyRules.GetLimit(MagicalKind.Colossal) == 4 && FireflyRules.GetLimit(MagicalKind.Stump) == 1, "small places must have few fireflies");

// ---------------------------------------------------------------- Settings

// With the normal shares, exactly the same things must be chosen as before there were settings.
Random shareRandom = new Random(1);
for (int number = 0; number < 100000; number++)
{
    int randomNumber = shareRandom.Next();
    Check(Shares.IsChosen(randomNumber, 3, WildwoodConfig.NormalMossyGroundShare) == (randomNumber % 3 == 0), "mossy ground must stay the same");
    Check(Shares.IsChosen(randomNumber, 6, WildwoodConfig.NormalMushroomShare) == (randomNumber % 6 == 0), "mushrooms must stay the same");
    Check(Shares.IsChosen(randomNumber, 2, WildwoodConfig.NormalTreeShare) == (randomNumber % 2 == 0), "trees on monoliths must stay the same");
    Check(!Shares.IsChosen(randomNumber, 3, 0) && Shares.IsChosen(randomNumber, 3, 1), "0 is none and 1 is all");
}

HashSet<int> noWall = new HashSet<int>();
int bareBoulders = 0;
for (int chunkSeed = 0; chunkSeed < 1000; chunkSeed++)
{
    HashSet<int> bareColumns = BoulderMoss.GetBareColumns(boulder, noWall, chunkSeed, 0.7);
    Check(bareColumns.Count == 0 || bareColumns.SetEquals(boulder), "a boulder must be bare as a whole or not at all");
    bareBoulders += bareColumns.Count == 0 ? 0 : 1;
    Check(BoulderMoss.GetBareColumns(boulder, noWall, chunkSeed, 1).Count == 0, "with a share of 1, no boulder may be bare");
    Check(BoulderMoss.GetBareColumns(boulder, noWall, chunkSeed, 0).SetEquals(boulder), "with a share of 0, all boulders must be bare");
    Check(BoulderMoss.GetBareColumns(boulder, new HashSet<int>(boulder), chunkSeed, 0).Count == 0, "rock walls must keep their moss");
    float[] bareStrengths = BoulderMoss.GetStrengths(boulder, chunkSeed, 1, new HashSet<int>(boulder));
    Check(Array.TrueForAll(bareStrengths, strength => strength == 0f), "a bare boulder must have no moss on the ground");
}

Check(bareBoulders > 230 && bareBoulders < 370, "with a share of 0.7, about 3 in 10 boulders must be bare");

WildwoodConfig strangeConfig = new WildwoodConfig { BoulderAmount = -3, StumpAmount = 1000, ShareOfBouldersWithMoss = 7, ShareOfGiantStumps = -1, ShareOfGiantTrunks = 7 };
strangeConfig.LimitValues();
Check(strangeConfig is { LogAcrossRiverAmount: 1, LogAcrossStillWaterAmount: 1, SunkenWoodAmount: 1 }, "the other amounts must stay normal");
Check(strangeConfig is { ShareOfGiantStumps: 0, ShareOfGiantTrunks: 1, ShareOfColossalMonoliths: 0.5 }, "the shares of giant things must be limited");
Check(strangeConfig is { BoulderAmount: 0, StumpAmount: 5, ShareOfBouldersWithMoss: 1, FallenLogAmount: 1 }, "impossible settings must be limited");

Console.WriteLine("All checks passed.");

static StumpShape CreateStump(int seed)
{
    Random random = new Random(seed);

    // The crack can face any direction.
    return GiantStump.Create(seed * 0.7, () => (float)random.NextDouble());
}

// Checks one giant stump: open to the sky, a way in for a player, no floating and no nearly empty parts.
static void CheckStump(StumpShape shape, int seed)
{
    List<StumpBlock> stump = shape.Blocks;
    Dictionary<(int X, int Up, int Z), StumpBlock> blocks = new Dictionary<(int X, int Up, int Z), StumpBlock>();
    HashSet<(int X, int Up, int Z)> cells = new HashSet<(int X, int Up, int Z)>();
    int top = 0;
    foreach (StumpBlock block in stump)
    {
        Check(blocks.TryAdd((block.X, block.Up, block.Z), block), "a place must not have two blocks");
        bool isInReach = Math.Abs(block.X) <= GiantStump.Reach && Math.Abs(block.Z) <= GiantStump.Reach;
        Check(isInReach && block.Up >= -GiantStump.BuriedBlocks && block.Up < GiantStump.LargestHeight, "a giant stump must stay within its reach");
        top = Math.Max(top, block.Up + 1);

        int cellsBefore = cells.Count;
        foreach (CellBox box in block.Boxes)
        {
            for (int x = box.X1 / 4; x < box.X2 / 4; x++)
            {
                for (int up = box.Up1 / 4; up < box.Up2 / 4; up++)
                {
                    for (int z = box.Z1 / 4; z < box.Z2 / 4; z++)
                    {
                        Check(cells.Add((block.X * 4 + x, block.Up * 4 + up, block.Z * 4 + z)), "boxes must not overlap");
                    }
                }
            }
        }

        Check(cells.Count - cellsBefore >= 16, "a block must be filled to at least a quarter");
    }

    Check(top >= 9 && top <= GiantStump.LargestHeight, "a giant stump must have the right height");

    // The hollow is large enough for a home and has no roof.
    int freeColumns = 0;
    foreach ((int x, int z, int floor) in shape.HollowColumns)
    {
        bool isFree = !blocks.ContainsKey((x, 0, z)) && !blocks.ContainsKey((x, 1, z));
        freeColumns += isFree ? 1 : 0;
        Check(floor == 0 || !blocks.ContainsKey((x, 0, z)), "no wood may hang above a dip in the ground");
        for (int up = 0; up < GiantStump.LargestHeight && x * x + z * z <= 4; up++)
        {
            Check(!blocks.ContainsKey((x, up, z)), "the hollow must be open to the sky");
        }
    }

    Check(freeColumns >= 45, $"the hollow of stump {seed} is too small: {freeColumns} columns");

    // Move a box of 1 x 1 x 2 blocks, which is larger than a player, from the middle to the outside.
    HashSet<(int X, int Z)> visited = new HashSet<(int X, int Z)> { (0, 0) };
    Queue<(int X, int Z)> places = new Queue<(int X, int Z)>(visited);
    bool isOutside = false;
    while (!isOutside && places.TryDequeue(out (int X, int Z) place))
    {
        isOutside = place.X * place.X + place.Z * place.Z > 12 * 4 * 12 * 4;
        foreach ((int X, int Z) next in new[] { (place.X + 1, place.Z), (place.X - 1, place.Z), (place.X, place.Z + 1), (place.X, place.Z - 1) })
        {
            bool isFree = true;
            for (int cell = 0; cell < 4 * 4 * 8 && isFree; cell++)
            {
                isFree = !cells.Contains((next.X + cell % 4, cell / 16, next.Z + cell / 4 % 4));
            }

            if (isFree && visited.Add(next))
            {
                places.Enqueue(next);
            }
        }
    }

    Check(isOutside, $"a player must fit through the crack of stump {seed}");

    // Start anywhere. Everything else must be connected to it.
    HashSet<(int X, int Up, int Z)> reachedCells = new HashSet<(int X, int Up, int Z)> { cells.First() };
    Queue<(int X, int Up, int Z)> openCells = new Queue<(int X, int Up, int Z)>(reachedCells);
    while (openCells.TryDequeue(out (int X, int Up, int Z) cell))
    {
        (int X, int Up, int Z)[] neighbours =
        {
            (cell.X + 1, cell.Up, cell.Z), (cell.X - 1, cell.Up, cell.Z),
            (cell.X, cell.Up + 1, cell.Z), (cell.X, cell.Up - 1, cell.Z),
            (cell.X, cell.Up, cell.Z + 1), (cell.X, cell.Up, cell.Z - 1),
        };
        foreach ((int X, int Up, int Z) neighbour in neighbours)
        {
            if (cells.Contains(neighbour) && reachedCells.Add(neighbour))
            {
                openCells.Enqueue(neighbour);
            }
        }
    }

    Check(reachedCells.Count == cells.Count, "no part of a giant stump may float");
}

// Water at one height, with solid ground below it and on every side.
static void CheckPondIsClosed(PondShape pond, Func<int, int, int, bool> isSolid)
{
    foreach (((int x, int z), int bottom) in pond.Bottoms)
    {
        Check(bottom < pond.Water && isSolid(x, bottom, z), "a pond must have solid ground below it");
        foreach ((int stepX, int stepZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            Check(pond.Bottoms.ContainsKey((x + stepX, z + stepZ)) || isSolid(x + stepX, pond.Water, z + stepZ), "a pond must hold its water");
        }
    }
}

// All cells of a shape, 4 per block. No two boxes may overlap.
static HashSet<(int X, int Up, int Z)> GetCellsOfShape(List<ShapeBlock> shape)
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

// Nothing floats: every cell is connected to a cell that touches the ground or another solid block.
static void CheckIsCarried(List<ShapeBlock> shape, Func<int, int, int, bool> isSolid, string name)
{
    (int X, int Up, int Z)[] sides = { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) };
    HashSet<(int X, int Up, int Z)> cells = GetCellsOfShape(shape);
    Check(shape.TrueForAll(block => !isSolid(block.X, block.Y, block.Z)), $"{name} must not replace the ground");
    bool IsSolidCell(int x, int up, int z) => isSolid(x >> 2, up >> 2, z >> 2);
    Queue<(int X, int Up, int Z)> open = new Queue<(int X, int Up, int Z)>(cells.Where(cell => sides.Any(side => IsSolidCell(cell.X + side.X, cell.Up + side.Up, cell.Z + side.Z))));
    HashSet<(int X, int Up, int Z)> carried = new HashSet<(int X, int Up, int Z)>(open);
    while (open.TryDequeue(out (int X, int Up, int Z) cell))
    {
        foreach ((int stepX, int stepUp, int stepZ) in sides)
        {
            (int X, int Up, int Z) next = (cell.X + stepX, cell.Up + stepUp, cell.Z + stepZ);
            if (cells.Contains(next) && carried.Add(next))
            {
                open.Enqueue(next);
            }
        }
    }

    Check(carried.Count == cells.Count, $"{name}: {cells.Count - carried.Count} of {cells.Count} cells float");
}

// A large tree with a thick trunk, a wide crown, and no leaves far away from its wood.
static void CheckAncientTree(AncientTree tree, Func<int, int, int, bool> isSolid, string name)
{
    CheckIsCarried(tree.Wood, isSolid, name + " (tree)");
    int top = tree.Leaves.Max(leaf => leaf.Y) - tree.Ground;
    Check(top is >= 11 and <= AncientTree.LargestHeight, $"{name} must have a tall tree, but it has {top} blocks");
    int width = tree.Leaves.Max(leaf => leaf.X) - tree.Leaves.Min(leaf => leaf.X) + 1;
    Check(width is >= 11 and <= 2 * AncientTree.LargeReach + 1, $"{name} must have a tree with a wide crown, but it has {width} blocks");

    HashSet<(int X, int Up, int Z)> wood = tree.Wood.Select(block => (block.X, block.Y, block.Z)).ToHashSet();
    HashSet<(int X, int Up, int Z)> all = tree.Leaves.Select(leaf => (leaf.X, leaf.Y, leaf.Z)).ToHashSet();
    Check(!all.Overlaps(wood), $"{name} must not have leaves inside of its wood");
    all.UnionWith(wood);

    // Parts of a root can be cut off by the ground, but nearly everything must hang on the trunk.
    int reached = CountConnected(all, (tree.X, tree.Ground + 4, tree.Z));
    Check(reached >= 0.96 * all.Count, $"{name}: {all.Count - reached} of {all.Count} blocks of the tree are loose");
}

// A hollow trunk lies on the ground, and a player can walk upright from one end to the other.
static void CheckHollowTrunk(HollowTrunk trunk, Func<int, int, int> getGround, string name)
{
    TrunkSize size = trunk.Size;
    int GetFloor(int x, int z) => trunk.Floors.TryGetValue((x, z), out int floor) ? floor : getGround(x, z);
    CheckIsCarried(trunk.Wood, (x, y, z) => y <= GetFloor(x, z), name);
    Check(trunk.Wood.TrueForAll(block => Math.Max(Math.Abs(block.X), Math.Abs(block.Z)) <= size.Reach), $"{name} must stay in its chunks");
    foreach (((int x, int z), int floor) in trunk.Floors)
    {
        Check(Math.Abs(floor - getGround(x, z)) <= 2, $"{name} must not change the ground by more than 2 blocks");
    }

    HashSet<(int X, int Up, int Z)> cells = GetCellsOfShape(trunk.Wood);
    int? feetBefore = null;
    for (double along = -trunk.Length / 2 - 1; along <= trunk.Length / 2 + 1; along += 0.1)
    {
        double x = trunk.X + along * Math.Cos(trunk.Angle);
        double z = trunk.Z + along * Math.Sin(trunk.Angle);
        int feet = 1 + new[] { (-0.3, -0.3), (0.3, -0.3), (-0.3, 0.3), (0.3, 0.3) }.Max(corner => GetFloor((int)Math.Floor(x + corner.Item1), (int)Math.Floor(z + corner.Item2)));
        Check(feetBefore == null || Math.Abs(feet - feetBefore.Value) <= 1, $"{name} must have no high step in the way");
        feetBefore = feet;
        for (int cellX = (int)Math.Floor((x - 0.3) * 4); cellX <= (int)Math.Floor((x + 0.3) * 4); cellX++)
        {
            for (int cellZ = (int)Math.Floor((z - 0.3) * 4); cellZ <= (int)Math.Floor((z + 0.3) * 4); cellZ++)
            {
                // A player steps over splinters up to half a block at the edge of the way.
                for (int up = feet * 4 + 2; up < feet * 4 + 1.85 * 4; up++)
                {
                    Check(!cells.Contains((cellX, up, cellZ)), $"{name} must have room for a player, {along:F1} blocks from its middle");
                }
            }
        }
    }
}

static DenShape? CreateDen(DenKind kind, int seed, double angle, double slope)
{
    Random random = new Random(seed);
    return DenShape.Create(kind, angle, CreateDenGround(kind, angle, slope), () => (float)random.NextDouble());
}

// Ground that rises behind the opening, counted from the floor that DenModSystem would choose.
static int[,] CreateDenGround(DenKind kind, double angle, double slope)
{
    int GetHeight(double x, double z)
    {
        (double along, _) = DenShape.Turn(x, z, angle);
        return (int)Math.Round(Math.Max(0, kind.Front - along) * slope);
    }

    int radius = (int)Math.Ceiling(kind.RoomRadius);
    int lowestAbove = int.MaxValue;
    for (int x = -radius; x <= radius; x++)
    {
        for (int z = -radius; z <= radius; z++)
        {
            lowestAbove = Math.Min(lowestAbove, GetHeight(x, z));
        }
    }

    // The ground before the opening has the height 0.
    int floor = Math.Min(lowestAbove - kind.Depth, 0);
    int side = 2 * kind.Reach + 1;
    int[,] natural = new int[side, side];
    for (int x = 0; x < side; x++)
    {
        for (int z = 0; z < side; z++)
        {
            natural[x, z] = GetHeight(x - kind.Reach, z - kind.Reach) - floor;
        }
    }

    return natural;
}

// Checks one den: a hollow with a roof, an open way out for a player, and nothing piled up above it.
static void CheckDen(DenKind kind, DenShape den, double angle, int[,] natural)
{
    int spill = 0;
    foreach (DenBlock block in den.Blocks)
    {
        foreach (CellBox box in block.Boxes)
        {
            Check((box.X1 | box.X2 | box.Up1 | box.Up2 | box.Z1 | box.Z2) % CellGrid.CubesPerCell == 0, "a den must be made of coarse cells");
            bool isEarthAbove = box.Material == DenShape.Earth && block.Up >= natural[block.X + kind.Reach, block.Z + kind.Reach];
            if (isEarthAbove)
            {
                // The middle of a block with some of this earth can lie a little behind the opening.
                (double along, _) = DenShape.Turn(block.X, block.Z, angle);
                Check(along > kind.Front - 0.7 && box.Up2 <= 8, "dug earth must only lie low before the opening");
                spill += (box.X2 - box.X1) * (box.Z2 - box.Z1);
            }
        }
    }

    Check(spill <= 14 * 16 * 16, "there must be no mound of earth");
    Check(den.Blocks.Count(block => block.Boxes.Count > 0) <= 260, $"a {kind.Name} must not have too many chiselled blocks");
    Check(den.Blocks.Exists(block => block.Boxes.Exists(box => box.Material == DenShape.Bedding)), $"a {kind.Name} must have a heap of dry grass");

    Dictionary<(int X, int Up, int Z), DenBlock> blocks = new Dictionary<(int X, int Up, int Z), DenBlock>();
    foreach (DenBlock block in den.Blocks)
    {
        Check(blocks.TryAdd((block.X, block.Up, block.Z), block), "a place must not have two blocks");
        Check(Math.Abs(block.X) <= kind.Reach && Math.Abs(block.Z) <= kind.Reach && block.Up >= 0, "a den must stay within its reach");
        int cubes = 0;
        foreach (CellBox box in block.Boxes)
        {
            cubes += (box.X2 - box.X1) * (box.Up2 - box.Up1) * (box.Z2 - box.Z1);
        }

        Check(cubes == 0 || cubes >= 2 * 4 * 4 * 4, "a den must not leave crumbs");
    }

    // True if this point is earth or rock. All lengths are in blocks.
    bool IsFilled(double x, double up, double z)
    {
        int blockX = (int)Math.Round(x);
        int blockUp = (int)Math.Floor(up);
        int blockZ = (int)Math.Round(z);
        if (!blocks.TryGetValue((blockX, blockUp, blockZ), out DenBlock? block))
        {
            return Math.Abs(blockX) <= kind.Reach
                && Math.Abs(blockZ) <= kind.Reach
                && up < den.Surface[blockX + kind.Reach, blockZ + kind.Reach];
        }

        double cubeX = (x - blockX + 0.5) * 16;
        double cubeUp = (up - blockUp) * 16;
        double cubeZ = (z - blockZ + 0.5) * 16;
        return block.Boxes.Exists(box =>
            cubeX >= box.X1 && cubeX < box.X2 && cubeUp >= box.Up1 && cubeUp < box.Up2 && cubeZ >= box.Z1 && cubeZ < box.Z2);
    }

    // The way in, as wide and high as the animal. A bear den also lets a player walk in.
    double halfWidth = kind == DenKind.Burrow ? 0.12 : 0.3;
    double height = kind == DenKind.Bear ? 1.85 : kind == DenKind.Wolf ? 1.1 : 0.6;
    for (double along = 0; along <= kind.Front + 0.3; along += 0.2)
    {
        for (double across = -halfWidth; across <= halfWidth; across += halfWidth)
        {
            for (double up = 0.05; up <= height; up += 0.2)
            {
                double x = along * Math.Cos(angle) - across * Math.Sin(angle);
                double z = along * Math.Sin(angle) + across * Math.Cos(angle);
                if (IsFilled(x, up, z))
                {
                    Check(false, $"the way into a {kind.Name} must be free, but not at {along:F1}, {across:F1}, {up:F2}");
                }
            }
        }
    }

    // Walk a player out of the trench. He is 0.6 wide and 1.85 high, climbs half blocks, and may sidestep.
    bool HasRoom(double along, double across, double feet)
    {
        foreach (double offsetX in new[] { -0.3, 0, 0.3 })
        {
            foreach (double offsetZ in new[] { -0.3, 0, 0.3 })
            {
                double x = along * Math.Cos(angle) - across * Math.Sin(angle) + offsetX;
                double z = along * Math.Sin(angle) + across * Math.Cos(angle) + offsetZ;
                for (double up = feet + 0.1; up < feet + 1.85; up += 0.25)
                {
                    if (IsFilled(x, up, z))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    double playerFeet = 0;
    double exit = kind.Reach - 1.5;
    // The edge of the roof is uneven, so start a little before it.
    for (double along = kind.Front + 0.75; along <= exit; along += 0.03)
    {
        double[] sidesteps = { 0, 0.1, -0.1, 0.2, -0.2, 0.3, -0.3 };
        double step = new[] { 0, 0.25, 0.5 }.FirstOrDefault(step => sidesteps.Any(across => HasRoom(along, across, playerFeet + step)), -1);
        Check(step >= 0, $"a player must get out of a {kind.Name}, but is stuck at {along:F1}");
        playerFeet += step;
    }

    int groundAtExit = natural[kind.Reach + (int)Math.Round(exit * Math.Cos(angle)), kind.Reach + (int)Math.Round(exit * Math.Sin(angle))];
    Check(playerFeet >= groundAtExit - 0.5, $"the trench of a {kind.Name} must lead up to the ground");

    // Straight up from the hollow there must be a roof.
    for (int x = -kind.Reach; x <= kind.Reach; x++)
    {
        for (int z = -kind.Reach; z <= kind.Reach; z++)
        {
            bool hasRoof = false;
            // Above the heap of dry grass.
            for (double up = 1.1; up < 9; up += 0.25)
            {
                hasRoof |= IsFilled(x, up, z);
            }

            Check(hasRoof || !den.IsRoom(x, z), "the hollow must have a roof");
        }
    }
}

static ColossalShape CreateColossal(StoneOutline outline, int seed)
{
    Random random = new Random(seed);
    return ColossalMonolith.Create(outline, () => (float)random.NextDouble());
}

// Checks one colossal monolith: nothing floats, it has the right size, and it is bare rock.
static void CheckColossal(ColossalShape colossal, string name)
{
    // The command "locate" needs at least 400 chiselled blocks.
    int chiselledBlocks = colossal.Blocks.Count(block => block.Up >= 3 && block.Part == MonolithPart.ChiselledRock);
    Check(chiselledBlocks >= 450,$"{name} has only {chiselledBlocks} chiselled blocks, so nobody would find it");
    var materials = new Dictionary<(int X, int Up, int Z), byte>();
    var blocks = new HashSet<(int X, int Up, int Z)>();
    var fullBlocks = new HashSet<(int X, int Up, int Z)>();
    int top = 0;
    foreach (MonolithBlock block in colossal.Blocks)
    {
        bool isInReach = Math.Abs(block.X) <= ColossalMonolith.Reach && Math.Abs(block.Z) <= ColossalMonolith.Reach;
        Check(isInReach && block.Up >= -ColossalMonolith.BuriedBlocks, "a colossal monolith must stay within its reach");
        Check(blocks.Add((block.X, block.Up, block.Z)), "blocks must not be listed twice");
        top = Math.Max(top, block.Up + 1);
        List<CellBox> boxes = block.Boxes;
        if (block.Part == MonolithPart.FullRock)
        {
            fullBlocks.Add((block.X, block.Up, block.Z));
            boxes = new List<CellBox> { new CellBox(0, 0, 0, 16, 16, 16, Monolith.Rock) };
        }

        Check(boxes.Count >= 1 && boxes.Count <= 24, "a block must not have too many boxes");
        int cellsInBlock = 0;
        foreach (CellBox box in boxes)
        {
            for (int x = box.X1 / 4; x < box.X2 / 4; x++)
            {
                for (int up = box.Up1 / 4; up < box.Up2 / 4; up++)
                {
                    for (int z = box.Z1 / 4; z < box.Z2 / 4; z++)
                    {
                        var cell = (block.X * 4 + x, block.Up * 4 + up, block.Z * 4 + z);
                        Check(materials.TryAdd(cell, box.Material), "boxes must not overlap");
                        cellsInBlock++;
                    }
                }
            }
        }

        Check(cellsInBlock >= 16, "a block must be filled to at least a quarter");
    }

    // The broken top can take away a few blocks of the planned height.
    bool isRightHeight = top >= ColossalMonolith.SmallestHeight - 3 && top <= ColossalMonolith.LargestHeight;
    Check(isRightHeight, $"{name} must have the right height, not {top} blocks");

    // The stone and its fallen pieces all stand in the ground. So fill the ground for this check, and then
    // everything must be connected to it.
    var solidCells = new HashSet<(int X, int Up, int Z)>(materials.Keys);
    int reachInCells = (ColossalMonolith.Reach + 1) * 4;
    for (int x = -reachInCells; x <= reachInCells; x++)
    {
        for (int z = -reachInCells; z <= reachInCells; z++)
        {
            for (int up = -ColossalMonolith.BuriedBlocks * 4; up < 0; up++)
            {
                solidCells.Add((x, up, z));
            }
        }
    }

    Check(CountConnected(solidCells, (0, -1, 0)) == solidCells.Count, "no part of a colossal monolith may float");

    Check(materials.Values.All(material => material == Monolith.Rock), $"{name} must be bare rock");

    foreach (VinePiece piece in colossal.Vines)
    {
        Check(!blocks.Contains((piece.X, piece.Up, piece.Z)), "a vine must not grow inside of the stone");
        Check(fullBlocks.Contains((piece.X - piece.SideX, piece.Up, piece.Z - piece.SideZ)), "a vine must have a full block behind it");
    }

    foreach ((int x, int up, int z) in colossal.GlowSpots)
    {
        Check(!blocks.Contains((x, up, z)) && fullBlocks.Contains((x, up + 1, z)), "a glowworm must hang below a full block");
    }
}

// The world generation asks about single regions, and the search command takes the list. Both must agree.
static void CheckShareOfPlaces(
    string name,
    Func<long, int, int, bool, double, bool> isChosenRegion,
    Func<long, int, int, int, bool, double, List<(int RegionX, int RegionZ)>> findRegionsNear)
{
    foreach (bool isTesting in new[] { false, true })
    {
        // A wide area, because there is only one colossal monolith per 10240 x 10240 blocks.
        List<(int RegionX, int RegionZ)> all = findRegionsNear(DebugSeed, 300000, 300000, 250000, isTesting, 1);
        HashSet<(int RegionX, int RegionZ)> half = new HashSet<(int RegionX, int RegionZ)>(findRegionsNear(DebugSeed, 300000, 300000, 250000, isTesting, 0.5));
        Check(findRegionsNear(DebugSeed, 300000, 300000, 250000, isTesting, 0).Count == 0, $"with a share of 0, there must be no {name}");
        Check(half.Count > 0.44 * all.Count && half.Count < 0.56 * all.Count, $"with a share of 0.5, there must be about half of the {name}, not {half.Count} of {all.Count}");
        Check(half.IsSubsetOf(all), $"a smaller share must not move any {name}");
        foreach ((int regionX, int regionZ) in all)
        {
            Check(isChosenRegion(DebugSeed, regionX, regionZ, isTesting, 1), $"with a share of 1, all places for {name} must be used");
            Check(!isChosenRegion(DebugSeed, regionX, regionZ, isTesting, 0), $"with a share of 0, no place for {name} may be used");
            Check(isChosenRegion(DebugSeed, regionX, regionZ, isTesting, 0.5) == half.Contains((regionX, regionZ)), $"the world and the search must agree about {name}");
        }
    }
}

// Lists the regions that may get a colossal monolith, the nearest first.
static void PrintColossalRegions(long worldSeed, int startX, int startZ, int distance, bool isTesting)
{
    Console.WriteLine("Middle of each region, counted from your position. The stone can stand up to 208 blocks beside it, in both directions.");
    foreach ((int regionX, int regionZ) in ColossalSites.FindRegionsNear(worldSeed, startX, startZ, distance, isTesting))
    {
        int differenceX = regionX * 512 + 256 - startX;
        int differenceZ = regionZ * 512 + 256 - startZ;
        string eastOrWest = differenceX >= 0 ? "east" : "west";
        string southOrNorth = differenceZ >= 0 ? "south" : "north";
        bool isUsed = isTesting || ColossalSites.IsChosenRegion(worldSeed, regionX, regionZ, isTesting, new WildwoodConfig().ShareOfColossalMonoliths);
        string note = isUsed ? "" : " (not used with the default share)";
        Console.WriteLine($"{Math.Abs(differenceX)} {eastOrWest}, {Math.Abs(differenceZ)} {southOrNorth}{note}");
    }
}

// Checks one monolith: nothing floats, no block is nearly empty, and the size is right. Returns its height.
static int CheckMonolith(List<MonolithBlock> monolith, bool wantsTree)
{
    // All small cubes would be very many. All boxes fit the grid of 4 cubes, so count cells instead.
    var cells = new HashSet<(int X, int Up, int Z)>();
    var solidBlocks = new HashSet<(int X, int Up, int Z)>();
    var leaves = new HashSet<(int X, int Up, int Z)>();
    int highestRock = 0;
    int woodBlocks = 0;

    // With 400 chiselled blocks, the search would take it for a colossal one. With less than 8, for none.
    int chiselledBlocks = monolith.Count(block => block.Up >= 0 && block.Part == MonolithPart.ChiselledRock);
    Check(chiselledBlocks >= 8 && chiselledBlocks < 400, $"a monolith must not have {chiselledBlocks} chiselled blocks");
    foreach (MonolithBlock block in monolith)
    {
        bool isInReach = Math.Abs(block.X) <= Monolith.Reach && Math.Abs(block.Z) <= Monolith.Reach;
        Check(isInReach && block.Up >= -Monolith.BuriedBlocks, "a monolith must stay within its reach");
        var position = (block.X, block.Up, block.Z);
        if (block.Part == MonolithPart.Leaves)
        {
            Check(leaves.Add(position), "leaves must not be listed twice");
            continue;
        }

        Check(solidBlocks.Add(position), "blocks must not be listed twice");
        woodBlocks += block.Part == MonolithPart.Wood ? 1 : 0;
        if (block.Part != MonolithPart.Wood)
        {
            highestRock = Math.Max(highestRock, block.Up + 1);
        }

        // A full block of rock is one box that fills everything.
        List<CellBox> boxes = block.Boxes;
        if (block.Part == MonolithPart.FullRock)
        {
            boxes = new List<CellBox> { new CellBox(0, 0, 0, 16, 16, 16, Monolith.Rock) };
        }

        Check(boxes.Count <= 24, "a block of a monolith must not have too many boxes");
        int cellsInBlock = 0;
        foreach (CellBox box in boxes)
        {
            Check(box.Material == Monolith.Rock || block.Part == MonolithPart.Wood, "only blocks marked as wood may have anything but rock");
            for (int x = box.X1 / 4; x < box.X2 / 4; x++)
            {
                for (int up = box.Up1 / 4; up < box.Up2 / 4; up++)
                {
                    for (int z = box.Z1 / 4; z < box.Z2 / 4; z++)
                    {
                        Check(cells.Add((block.X * 4 + x, block.Up * 4 + up, block.Z * 4 + z)), "boxes must not overlap");
                        cellsInBlock++;
                    }
                }
            }
        }

        Check(cellsInBlock >= 16, "a block of a monolith must be filled to at least a quarter");
    }

    // The slanted top and the wear can take away a block of the planned height.
    Check(highestRock >= Monolith.SmallestHeight - 1 && highestRock <= Monolith.LargestHeight, "a monolith must have the right height");
    Check(wantsTree == woodBlocks > 0 && wantsTree == leaves.Count > 0, "only a monolith with a tree may have wood and leaves");

    // Walk through the stone and the wood, from the lowest cell in the middle.
    int reached = CountConnected(cells, (2, -Monolith.BuriedBlocks * 4, 2));
    Check(reached == cells.Count, "no part of a monolith may float");

    // The same for whole blocks, now with the leaves.
    var allBlocks = new HashSet<(int X, int Up, int Z)>(solidBlocks);
    allBlocks.UnionWith(leaves);
    Check(allBlocks.Count == solidBlocks.Count + leaves.Count, "leaves must not be inside of wood or rock");
    Check(CountConnected(allBlocks, (0, -Monolith.BuriedBlocks, 0)) == allBlocks.Count, "no leaves may float");
    return highestRock;
}

// Counts the positions that can be reached from a start by steps to directly touching positions.
static int CountConnected(HashSet<(int X, int Up, int Z)> positions, (int X, int Up, int Z) start)
{
    Check(positions.Contains(start), "the start must be a part of the shape");
    var reached = new HashSet<(int X, int Up, int Z)> { start };
    var open = new Queue<(int X, int Up, int Z)>();
    open.Enqueue(start);
    while (open.Count > 0)
    {
        (int x, int up, int z) = open.Dequeue();
        var neighbours = new[]
        {
            (x + 1, up, z), (x - 1, up, z), (x, up + 1, z), (x, up - 1, z), (x, up, z + 1), (x, up, z - 1),
        };
        foreach (var neighbour in neighbours)
        {
            if (positions.Contains(neighbour) && reached.Add(neighbour))
            {
                open.Enqueue(neighbour);
            }
        }
    }

    return reached.Count;
}

// Lists the places where a monolith may stand, the nearest first.
static void PrintMonolithCandidates(long worldSeed, int startX, int startZ, int distance)
{
    Console.WriteLine($"Middle of the candidate chunk. The real stone can stand up to {MonolithSites.LargestShift} blocks beside it, in both directions.");
    foreach ((int x, int z) in MonolithSites.FindNear(worldSeed, startX, startZ, distance))
    {
        int differenceX = x - startX;
        int differenceZ = z - startZ;
        string eastOrWest = differenceX >= 0 ? "east" : "west";
        string southOrNorth = differenceZ >= 0 ? "south" : "north";
        string tree = MonolithSites.HasTree(worldSeed, x / 32, z / 32) ? "with a tree" : "without a tree";
        Console.WriteLine($"x {x}, z {z}: {Math.Abs(differenceX)} {eastOrWest}, {Math.Abs(differenceZ)} {southOrNorth}, {tree}");
    }
}

// Builds one step over dry ground that is equally high everywhere.
static SpanColumn? Dry(int ground)
{
    return new SpanColumn(ground, ground, ground, -1);
}

// Builds one step over water. The river bed is 3 blocks below the surface.
static SpanColumn? Water()
{
    int riverBed = WaterSurface - 3;
    return new SpanColumn(riverBed, riverBed, riverBed, WaterSurface);
}

// Builds one step across a straight river.
static SpanColumn? River(int offset, int halfWidth, int bankHeight)
{
    bool isWater = Math.Abs(offset) <= halfWidth;
    return isWater ? Water() : Dry(bankHeight);
}

static void Check(bool isCorrect, string rule)
{
    if (!isCorrect)
    {
        throw new Exception("Check failed: " + rule);
    }
}
