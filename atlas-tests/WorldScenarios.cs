using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Atlas.Api;
using Atlas.XUnit;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Xunit.Abstractions;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Wildwood.AtlasTests;

/// <summary>
/// Tests on a real server: does the game start with Wildwood without complaints, does real land get
/// the props of Wildwood, and does the search command find the rare ones? All tests share one server and one world.
/// </summary>
[AtlasWorld(Seed = 319151634, WorldType = "standard", PlayStyle = "surviveandbuild")]
public class WorldScenarios : WildwoodScenarioBase
{
    // The flat world of the game has no height differences at all.
    private const int SmallestHeightRange = 5;

    // Splinters on the floor of a hollow trunk. Players climb this without a jump.
    private const double HighestStep = 0.5;

    public WorldScenarios(ITestOutputHelper output)
        : base(output)
    {
    }

    [AtlasScenario]
    public void Game_starts_with_wildwood_without_complaints()
    {
        PrintTimeAndMemory("Server is ready");
        Assert.Equal("1.22.8", GameVersion.ShortGameVersion);

        // The built test lies in atlas-tests/bin/Release/net10.0. AppContext.BaseDirectory is the game folder here.
        string testFolder = Path.GetDirectoryName(typeof(WorldScenarios).Assembly.Location)!;
        using JsonDocument modInfo = JsonDocument.Parse(File.ReadAllText(Path.Combine(testFolder, "../../../../mod/modinfo.json")));
        Assert.Equal(modInfo.RootElement.GetProperty("version").GetString(), World.Api.ModLoader.GetMod("wildwood")?.Info.Version);
        CheckLog();
    }

    [AtlasScenario(TimeoutMs = 1_200_000)]
    public async Task Real_land_has_tree_roots()
    {
        const int chunkSize = GlobalConstants.ChunkSize;
        const int side = 24;
        int firstChunkX = World.Spawn.X / chunkSize - side / 2;
        int firstChunkZ = World.Spawn.Z / chunkSize - side / 2;
        await LoadLand(firstChunkX, firstChunkZ, firstChunkX + side - 1, firstChunkZ + side - 1);

        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        int lowest = int.MaxValue;
        int highest = 0;
        int roots = 0;
        for (int chunkX = firstChunkX; chunkX < firstChunkX + side; chunkX++)
        {
            for (int chunkZ = firstChunkZ; chunkZ < firstChunkZ + side; chunkZ++)
            {
                BlockPos middle = new BlockPos(chunkX * chunkSize + chunkSize / 2, 0, chunkZ * chunkSize + chunkSize / 2, 0);
                int ground = blockAccessor.GetTerrainMapheightAt(middle);
                lowest = Math.Min(lowest, ground);
                highest = Math.Max(highest, ground);

                for (int chunkY = 0; chunkY < World.Api.WorldManager.MapSizeY / chunkSize; chunkY++)
                {
                    IServerChunk? chunk = World.Api.WorldManager.GetChunk(chunkX, chunkY, chunkZ);
                    Assert.True(chunk != null, $"Chunk {chunkX}, {chunkY}, {chunkZ} is not loaded.");
                    roots += chunk!.BlockEntities.Keys.Count(position => TreeRoot.IsRoot(blockAccessor, position));
                }
            }
        }

        output.WriteLine("Ground height: {0} to {1}. Tree roots: {2}.", lowest, highest, roots);
        CheckLog();
        Assert.True(highest - lowest >= SmallestHeightRange, $"The world is flat: the ground is at {lowest} to {highest}.");
        Assert.True(roots > 0, "The land is real, but has no tree roots. Maybe there is no forest near the spawn.");
    }

    /// <summary>Wildwood's rocks give loose stones and its wood gives a log, but the chiselled block of a player stays his own.</summary>
    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Our_rocks_give_loose_stones_and_a_players_block_does_not()
    {
        IWorldAccessor game = World.Api.World;
        BlockPos position = new BlockPos(World.Spawn.X, 0, World.Spawn.Z, 0);
        await LoadAround(position, 6);
        position.Y = game.BlockAccessor.GetTerrainMapheightAt(position) + 40;
        Block rock = game.GetBlock(new AssetLocation("rock-granite"))!;
        Block log = game.GetBlock(new AssetLocation("log-placed-oak-ud"))!;
        ITestPlayer miner = await World.JoinPlayer("Miner");
        await miner.ExecuteCommand("/gamemode survival");
        await miner.GiveItem("game:pickaxe-steel", 1);
        output.WriteLine("The miner holds {0}.", miner.Player.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible.Code);
        string Show(ItemStack[]? stacks) => string.Join(", ", (stacks ?? Array.Empty<ItemStack>()).Select(stack => $"{stack.StackSize} {stack.Collectible.Code.Path}"));

        // What the game itself does with a whole rock, first alone in the air and then between other rocks.
        game.BlockAccessor.SetBlock(rock.Id, position);
        output.WriteLine("Whole rock in the air: {0} without a player, {1} with a pickaxe", Show(rock.GetDrops(game, position, null)), Show(rock.GetDrops(game, position, miner.Player)));
        foreach (BlockFacing face in BlockFacing.ALLFACES)
        {
            game.BlockAccessor.SetBlock(rock.Id, position.AddCopy(face));
        }

        output.WriteLine("Whole rock between rocks: {0} without a player, {1} with a pickaxe", Show(rock.GetDrops(game, position, null)), Show(rock.GetDrops(game, position, miner.Player)));
        foreach (BlockFacing face in BlockFacing.ALLFACES)
        {
            game.BlockAccessor.SetBlock(0, position.AddCopy(face));
        }

        ItemStack[] Break(string name, Block material, int height)
        {
            // One box over the whole block up to this height, packed like BlockEntityMicroBlock.ToUint does it. The
            // tests don't reference the game's survival mod.
            List<uint> boxes = new List<uint> { (15u << 12) | ((uint)(height - 1) << 16) | (15u << 20) };
            Block chiselled = game.GetBlock(new AssetLocation("chiseledblock"))!;
            Assert.True(TreeRoot.TryPlace(game.BlockAccessor, chiselled, position, new[] { material }, boxes, name));
            ItemStack[] stacks = game.BlockAccessor.GetBlock(position).GetDrops(game, position, miner.Player);
            ItemStack[] withoutPlayer = game.BlockAccessor.GetBlock(position).GetDrops(game, position, null);
            output.WriteLine("{0}/16 of {1}: {2} with a pickaxe, {3} without a player", height, name.Split('\n')[0], Show(stacks), Show(withoutPlayer));
            Assert.Equal(stacks.Select(stack => stack.Collectible.Code), withoutPlayer.Select(stack => stack.Collectible.Code));
            game.BlockAccessor.SetBlock(0, position);
            return stacks;
        }

        foreach (string name in new[] { ShapeLook.BoulderName, Monolith.BlockName, DenModSystem.BlockName })
        {
            foreach (int height in new[] { 4, 8, 15 })
            {
                ItemStack stones = Assert.Single(Break(name, rock, height));
                Assert.Equal("stone-granite", stones.Collectible.Code.Path);
                Assert.InRange(stones.StackSize, 1, 3);
            }
        }

        Assert.Contains(Break("The statue of a player", rock, 8), stack => stack.Collectible.Code.Path.StartsWith("chiseledblock"));
        Assert.Equal("log-placed-oak-ud", Assert.Single(Break(TreeRoot.RootName, log, 8)).Collectible.Code.Path);

        // Thin branches in water give a stick, and the earth of a den gives its soil. The same blocks of a player don't.
        Block branch = game.GetBlock(new AssetLocation("debarkedlog-veryaged-ud"))!;
        ItemStack stick = Assert.Single(Break(TreeRoot.BranchName, branch, 4));
        Assert.Equal("1 stick", Show(new[] { stick }));
        Block soil = game.GetBlock(new AssetLocation("soil-low-none"))!;
        ItemStack earth = Assert.Single(Break(DenModSystem.BlockName, soil, 8));
        Assert.Equal("1 soil-low-none", Show(new[] { earth }));
        Assert.Contains(Break("The fence of a player", branch, 4), stack => stack.Collectible.Code.Path.StartsWith("chiseledblock"));
        Assert.Contains(Break("The path of a player", soil, 8), stack => stack.Collectible.Code.Path.StartsWith("chiseledblock"));

        // The real ones, each in its place. The land around the spawn has boulders at the water.
        List<string> problems = new List<string>();
        foreach (LocateKind? kind in new LocateKind?[] { null, LocateKind.Monolith, LocateKind.Colossal, LocateKind.MagicPond })
        {
            LocateResult? result = kind == null ? null : await Locate(kind.Value);
            Assert.True(result == null || result.Place != null, $"No {kind} found.");
            if (result != null)
            {
                await LoadAround(result.Place!, 2);
            }

            string place = kind == LocateKind.MagicPond ? $"MagicPond ({result!.Pond!.Formation})" : kind?.ToString() ?? "Spawn";
            CheckDropsOfRocks(place, result?.Place ?? World.Spawn, kind == null ? 5 : 1, miner.Player, problems);
        }

        // The log says "Rock formation at a Pond" for this place on this seed.
        BlockPos formation = new BlockPos(511988, 119, 512187, 0);
        CheckDropsOfRocks("Rock formation", formation, 0, miner.Player, problems);
        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(40)));
        CheckLog();
    }

    /// <summary>Asks each of Wildwood's rocks around a place, and each whole rock beside one, what it gives a player. Then mines one.</summary>
    private void CheckDropsOfRocks(string place, BlockPos middle, int chunksAround, IServerPlayer miner, List<string> problems)
    {
        IWorldAccessor game = World.Api.World;
        IBlockAccessor blockAccessor = game.BlockAccessor;
        string[] names = { Monolith.BlockName, ShapeLook.BoulderName, DenModSystem.BlockName };
        Dictionary<string, int> drops = new Dictionary<string, int>();
        HashSet<BlockPos> wholeRocks = new HashSet<BlockPos>();
        BlockPos? toMine = null;
        void Ask(string kind, BlockPos position)
        {
            foreach (string code in blockAccessor.GetBlock(position, BlockLayersAccess.Solid).GetDrops(game, position, miner).Select(stack => stack.Collectible.Code.Path).DefaultIfEmpty("nothing"))
            {
                drops[$"{kind}: {code}"] = drops.GetValueOrDefault($"{kind}: {code}") + 1;
                if (code.StartsWith("rock-"))
                {
                    problems.Add($"{kind} gives {code} at /tp ={position.X} {position.Y} ={position.Z} ({place}).");
                }
            }
        }

        for (int number = 0; number < (2 * chunksAround + 1) * (2 * chunksAround + 1); number++)
        {
            int chunkX = middle.X / GlobalConstants.ChunkSize + number % (2 * chunksAround + 1) - chunksAround;
            int chunkZ = middle.Z / GlobalConstants.ChunkSize + number / (2 * chunksAround + 1) - chunksAround;
            for (int chunkY = 0; chunkY < World.Api.WorldManager.MapSizeY / GlobalConstants.ChunkSize; chunkY++)
            {
                foreach (BlockPos position in World.Api.WorldManager.GetChunk(chunkX, chunkY, chunkZ)?.BlockEntities.Keys.ToArray() ?? Array.Empty<BlockPos>())
                {
                    string? name = names.FirstOrDefault(name => TreeRoot.HasName(blockAccessor, position, name));
                    if (name == null)
                    {
                        continue;
                    }

                    bool isInWater = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid).Id != 0;
                    Ask(name.Split('\n')[0] + (isInWater ? " in water" : ""), position);
                    if (name != DenModSystem.BlockName && (toMine == null || isInWater))
                    {
                        toMine = position.Copy();
                    }

                    wholeRocks.UnionWith(BlockFacing.ALLFACES.Select(face => position.AddCopy(face))
                        .Where(beside => blockAccessor.GetBlock(beside, BlockLayersAccess.Solid).FirstCodePart() == "rock"));
                }
            }
        }

        foreach (BlockPos position in wholeRocks)
        {
            Ask("Whole rock beside one", position);
        }

        output.WriteLine("{0}: {1}", place, string.Join(", ", drops.OrderBy(drop => drop.Key).Select(drop => $"{drop.Key} x {drop.Value}")));
        Assert.True(toMine != null, $"There is no rock of ours at {place}.");

        // The way of the game when a player has finished mining a block.
        HashSet<long> known = game.GetEntitiesAround(toMine!.ToVec3d(), 6, 6).Select(entity => entity.EntityId).ToHashSet();
        blockAccessor.BreakBlock(toMine, miner);
        string[] onGround = game.GetEntitiesAround(toMine.ToVec3d(), 6, 6)
            .Where(entity => !known.Contains(entity.EntityId)).OfType<EntityItem>().Select(item => item.Itemstack.Collectible.Code.Path).ToArray();
        output.WriteLine("{0}: mining ={1} {2} ={3} gave {4}", place, toMine.X, toMine.Y, toMine.Z, string.Join(", ", onGround));
        Assert.True(onGround.Length > 0 && onGround.All(code => code.StartsWith("stone-")), $"Mining a rock at {place} gave: {string.Join(", ", onGround)}");
    }

    [AtlasScenario(TimeoutMs = 1_200_000)]
    public async Task Dens_have_a_roof_and_ponds_hold_their_water()
    {
        const int chunkSize = GlobalConstants.ChunkSize;
        const int side = 32;
        int firstChunkX = World.Spawn.X / chunkSize - side / 2;
        int firstChunkZ = World.Spawn.Z / chunkSize - side / 2;
        await LoadLand(firstChunkX, firstChunkZ, firstChunkX + side - 1, firstChunkZ + side - 1);

        int dens = 0;
        int ponds = 0;
        List<string> problems = new List<string>();
        for (int chunk = 0; chunk < side * side; chunk++)
        {
            IMapChunk mapChunk = World.Api.WorldManager.GetMapChunk(firstChunkX + chunk % side, firstChunkZ + chunk / side);
            if (mapChunk.GetModdata<int[]>(DenModSystem.NoteKey) is { } den)
            {
                dens++;
                CheckDen(new BlockPos(den[0], den[1], den[2], 0), den[3], problems);
            }

            if (mapChunk.GetModdata<int[]>(PondModSystem.NoteKey) is { } pond)
            {
                ponds++;
                CheckPond(new BlockPos(pond[0], pond[1], pond[2], 0), problems);
            }
        }

        output.WriteLine("In {0} x {0} chunks: {1} dens and {2} ponds.", side, dens, ponds);
        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems));
        CheckLog();
        Assert.True(dens > 0, "There is no den near the spawn.");
        Assert.True(ponds > 0, "There is no pond near the spawn.");
    }

    /// <summary>A floor, free space and a roof in the middle, and a free way out at floor level.</summary>
    private void CheckDen(BlockPos floor, int direction, List<string> problems)
    {
        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        bool IsChiselled(Block block) => block.FirstCodePart() == "chiseledblock";

        // The game's carcasses and bones name no material, so they count as stone. But nothing collides with them.
        bool IsWholeEarth(Block block) => ForestWorld.IsGroundMaterial(block) && block.CollisionBoxes != null && !IsChiselled(block);
        bool IsEarth(Block block) => IsChiselled(block) || IsWholeEarth(block);
        void Expect(bool isCorrect, string problem)
        {
            if (!isCorrect)
            {
                problems.Add($"The den at /tp ={floor.X} {floor.Y + 1} ={floor.Z} {problem}.");
            }
        }

        Block inside = blockAccessor.GetBlock(floor.UpCopy(), BlockLayersAccess.Solid);
        output.WriteLine(
            "Den with its floor at ={0} {1} ={2}, opening towards {3} sixteenths of a circle, in its middle: {4}",
            floor.X, floor.Y, floor.Z, direction, inside.Code);
        Expect(ForestWorld.HasFullTop(blockAccessor.GetBlock(floor)), "has no floor");
        Expect(!IsEarth(inside), $"is filled up with {inside.Code}");
        Expect(Enumerable.Range(2, 8).Any(up => IsEarth(blockAccessor.GetBlock(floor.UpCopy(up), BlockLayersAccess.Solid))), "has no roof");

        // The blocks along the middle line of the opening. Chiselled ones are only cut at their edge.
        double angle = direction * Math.PI / 8;
        for (double along = 0; along <= DenKind.Burrow.Front + 0.5; along += 0.5)
        {
            BlockPos way = floor.AddCopy((int)Math.Round(along * Math.Cos(angle)), 1, (int)Math.Round(along * Math.Sin(angle)));
            Block block = blockAccessor.GetBlock(way, BlockLayersAccess.Solid);
            Expect(!IsWholeEarth(block), $"is blocked by {block.Code}, {along} blocks from its middle");
        }
    }

    /// <summary>All water is still and at one height, and the ground holds it on every side.</summary>
    private void CheckPond(BlockPos middle, List<string> problems)
    {
        const int mostColumns = 130;
        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        output.WriteLine("Pond at /tp ={0} {1} ={2}", middle.X, middle.Y + 2, middle.Z);
        HashSet<BlockPos> found = new HashSet<BlockPos> { middle };
        Queue<BlockPos> open = new Queue<BlockPos>(found);
        while (open.TryDequeue(out BlockPos? position))
        {
            Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
            if (fluid.Code.Path is not ("water-still-7" or "lakeice") || found.Count > mostColumns)
            {
                problems.Add($"The pond at /tp ={middle.X} {middle.Y + 2} ={middle.Z} is open, with {fluid.Code} at ={position.X} {position.Y} ={position.Z}.");
                return;
            }

            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                BlockPos beside = position.AddCopy(face);
                bool isHeld = ForestWorld.HasFullTop(blockAccessor.GetBlock(beside, BlockLayersAccess.Solid));
                if (!isHeld && found.Add(beside))
                {
                    open.Enqueue(beside);
                }
            }
        }
    }

    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Giant_stump_is_found_and_a_player_can_walk_in()
    {
        LocateResult result = await Locate(LocateKind.Stump);
        Assert.True(result.Place != null, "No giant stump found. The reasons are in the server log.");

        // The search does not keep the land loaded.
        const int chunkSize = GlobalConstants.ChunkSize;
        int chunkX = result.Place!.X / chunkSize;
        int chunkZ = result.Place.Z / chunkSize;
        bool isLoaded = false;
        ChunkLoadOptions options = new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => isLoaded = true };
        World.Api.WorldManager.LoadChunkColumnPriority(chunkX, chunkZ, options);
        await World.Until(() => isLoaded, LongestBatchTicks);

        GiantNote? note = GiantNote.Find(World.Api, GiantKind.Stump, chunkX, chunkZ);
        Assert.True(note != null, "The stump is not in the game's list of structures.");
        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        int middleX = note!.X;
        int middleZ = note.Z;

        // The highest natural ground of a column. A chiselled block has extra data and is not ground.
        int GetFloor(int x, int z)
        {
            int y = note.Ground + GiantStump.BuriedBlocks;
            for (; y > note.Ground - GiantStump.BuriedBlocks; y--)
            {
                Block block = blockAccessor.GetBlock(new BlockPos(x, y, z, 0));
                bool isRottenGround = y <= note.Ground && block.BlockMaterial == EnumBlockMaterial.Wood;
                if (block.EntityClass == null && (ForestWorld.IsGroundMaterial(block) || isRottenGround))
                {
                    break;
                }
            }

            return y;
        }

        for (int offset = 0; offset < 9; offset++)
        {
            int x = middleX + offset % 3 - 1;
            int z = middleZ + offset / 3 - 1;
            for (int up = 1; up <= GiantStump.LargestHeight; up++)
            {
                Block block = blockAccessor.GetBlock(new BlockPos(x, note.Ground + up, z, 0));
                bool isStump = block.BlockMaterial == EnumBlockMaterial.Wood || block.EntityClass != null;
                Assert.False(isStump, $"The hollow is not open to the sky at {x}, {z}: {block.Code}, {up} above the ground.");
            }
        }

        // Walk from the middle to the outside in steps of a quarter block. One block up or down is fine.
        (int X, int Z) start = (middleX * 4 + 2, middleZ * 4 + 2);
        Dictionary<(int X, int Z), int> feetByPlace = new Dictionary<(int X, int Z), int> { [start] = GetFloor(middleX, middleZ) + 1 };
        Queue<(int X, int Z)> places = new Queue<(int X, int Z)>(feetByPlace.Keys);
        bool isOutside = false;
        while (!isOutside && places.TryDequeue(out (int X, int Z) place))
        {
            isOutside = Math.Max(Math.Abs(place.X - start.X), Math.Abs(place.Z - start.Z)) >= (GiantStump.TrunkRadius + 3) * 4;
            foreach ((int X, int Z) next in new[] { (place.X + 1, place.Z), (place.X - 1, place.Z), (place.X, place.Z + 1), (place.X, place.Z - 1) })
            {
                double x = next.X / 4.0;
                double z = next.Z / 4.0;

                // The player stands on the highest ground below the four corners.
                int feet = 1 + new[]
                {
                    GetFloor((int)(x - 0.3), (int)(z - 0.3)),
                    GetFloor((int)(x + 0.3), (int)(z - 0.3)),
                    GetFloor((int)(x - 0.3), (int)(z + 0.3)),
                    GetFloor((int)(x + 0.3), (int)(z + 0.3)),
                }.Max();
                bool isLow = Math.Abs(feet - feetByPlace[place]) <= 1;
                if (isLow && !feetByPlace.ContainsKey(next) && HasRoom(x, feet, z))
                {
                    feetByPlace[next] = feet;
                    places.Enqueue(next);
                }
            }
        }

        output.WriteLine("Stump at {0}, {1}, {2}. Places visited on the way out: {3}.", middleX, note.Ground, middleZ, feetByPlace.Count);
        Assert.True(isOutside, "No way leads from the hollow through the crack.");
        CheckLog();
    }

    /// <summary>Counts the logs across ponds, lakes and rivers, and checks that wood in the water leaves no hole in it.</summary>
    private sealed record WaterCounts(int Waters, int WithLogAcross, int WithWoodInside, int WithStones, int WithBranches, int WithLilies, int WithFlatRocks, int WithStump);

    [AtlasScenario(TimeoutMs = 1_200_000)]
    public async Task Few_ponds_have_a_log_across_and_all_waters_have_stones_branches_and_lilies()
    {
        const int chunkSize = GlobalConstants.ChunkSize;
        const int side = 32;
        int firstChunkX = World.Spawn.X / chunkSize - side / 2;
        int firstChunkZ = World.Spawn.Z / chunkSize - side / 2;

        // The last step of Wildwood deletes the notes about its rocks. So copy them before that step.
        // Land that an earlier test has generated is not in this list.
        ConcurrentQueue<(int X, int Z, RockColumn Rock)> rocks = new ConcurrentQueue<(int X, int Z, RockColumn Rock)>();
        void CopyRockNotes(IChunkColumnGenerateRequest request)
        {
            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            RockNotes notes = RockNotes.TakeFrom(mapChunk);
            notes.Save(mapChunk);
            foreach (RockColumn rock in notes.Columns)
            {
                rocks.Enqueue((request.ChunkX * chunkSize + rock.ColumnIndex % chunkSize, request.ChunkZ * chunkSize + rock.ColumnIndex / chunkSize, rock));
            }
        }

        List<ChunkColumnGenerationDelegate> lastPass = World.Api.Event.GetRegisteredWorldGenHandlers("standard").OnChunkColumnGen[(int)EnumWorldGenPass.PreDone];
        lastPass.Insert(0, CopyRockNotes);
        await LoadLand(firstChunkX, firstChunkZ, firstChunkX + side - 1, firstChunkZ + side - 1);
        lastPass.Remove(CopyRockNotes);

        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        Dictionary<(int X, int Z), int> knownGrounds = new Dictionary<(int X, int Z), int>();

        // The highest natural ground. Wood can be in the height map of the game.
        int GetGround(int x, int z)
        {
            if (!knownGrounds.TryGetValue((x, z), out int ground))
            {
                BlockPos position = new BlockPos(x, 0, z, 0);
                position.Y = blockAccessor.GetTerrainMapheightAt(position) + 1;
                for (int depth = 0; depth < 12 && !IsNaturalGround(blockAccessor.GetBlock(position, BlockLayersAccess.Solid)); depth++)
                {
                    position.Y--;
                }

                ground = position.Y;
                knownGrounds[(x, z)] = ground;
            }

            return ground;
        }

        bool IsNaturalGround(Block block) => ForestWorld.IsGroundMaterial(block) && block.EntityClass == null;
        bool IsWet(int x, int y, int z) => blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Fluid).Id != 0;

        // The game makes springs in cliffs (GenRivulets): water with stone on 5 of its 6 sides.
        bool IsSpring(int x, int y, int z) => IsWet(x, y, z)
            && BlockFacing.ALLFACES.Count(face => blockAccessor.GetBlock(new BlockPos(x, y, z, 0).AddCopy(face), BlockLayersAccess.Solid).BlockMaterial == EnumBlockMaterial.Stone) == 5;

        // Follows flowing water back to where it comes from.
        bool ComesFromSpring((int X, int Y, int Z) start)
        {
            const int mostBlocks = 2000;
            List<(int X, int Y, int Z)> stream = new List<(int X, int Y, int Z)> { start };
            HashSet<(int X, int Y, int Z)> known = new HashSet<(int X, int Y, int Z)>(stream);
            for (int number = 0; number < stream.Count && number < mostBlocks; number++)
            {
                (int x, int y, int z) = stream[number];
                if (IsSpring(x, y, z))
                {
                    return true;
                }

                foreach (BlockFacing face in BlockFacing.ALLFACES)
                {
                    (int X, int Y, int Z) next = (x + face.Normali.X, y + face.Normali.Y, z + face.Normali.Z);
                    Block fluid = blockAccessor.GetBlock(new BlockPos(next.X, next.Y, next.Z, 0), BlockLayersAccess.Fluid);
                    bool belongsToStream = fluid.Id != 0
                        && (!fluid.Code.Path.StartsWith("water-still", StringComparison.Ordinal) || IsSpring(next.X, next.Y, next.Z));
                    if (belongsToStream && known.Add(next))
                    {
                        stream.Add(next);
                    }
                }
            }

            return false;
        }

        Dictionary<WaterKind, WaterCounts> counts = new();
        HashSet<(int X, int Z)> knownPonds = new HashSet<(int X, int Z)>();
        List<string> problems = new List<string>();
        List<string> flowing = new List<string>();

        // Without the outermost chunks, because WaterBody looks into the neighbours.
        for (int chunk = 0; chunk < (side - 2) * (side - 2); chunk++)
        {
            int startX = (firstChunkX + 1 + chunk % (side - 2)) * chunkSize;
            int startZ = (firstChunkZ + 1 + chunk / (side - 2)) * chunkSize;
            foreach (WaterBody body in WaterBody.FindAll(startX, startZ, (x, z) => IsWet(x, GetGround(x, z) + 1, z)))
            {
                bool isPond = body.Kind == WaterKind.Pond;
                if (body.Columns.Count < 12 || (isPond && !knownPonds.Add(body.FirstColumn)))
                {
                    continue;
                }

                bool hasLogAcross = false;
                bool hasWoodInside = false;
                bool hasStones = false;
                bool hasBranches = false;
                bool hasLilies = false;
                bool hasFlatRocks = false;
                bool hasStump = false;
                foreach ((int x, int z) in body.Columns)
                {
                    bool isInChunk = x >= startX && x < startX + chunkSize && z >= startZ && z < startZ + chunkSize;
                    if (!isPond && !isInChunk)
                    {
                        continue;
                    }

                    int surface = GetGround(x, z) + 1;
                    while (IsWet(x, surface + 1, z))
                    {
                        surface++;
                    }

                    // Water of the game or of other mods may flow, and stays as it is. Beside Wildwood's things, all of it must be still.
                    Block water = blockAccessor.GetBlock(new BlockPos(x, surface, z, 0), BlockLayersAccess.Fluid);
                    if (water.LiquidCode == "water" && !water.Code.Path.StartsWith("water-still", StringComparison.Ordinal))
                    {
                        string place = $"{water.Code.Path} in a {body.Kind} at /tp ={x} {surface} ={z}";
                        bool isFromSpring = ComesFromSpring((x, surface, z));
                        flowing.Add(isFromSpring ? place + ", from a spring of the game" : place);
                        if (!isFromSpring && FindOurThingNear(new BlockPos(x, surface, z, 0)) is { } thing)
                        {
                            problems.Add($"{place} flows beside {thing}.");
                        }
                    }

                    hasLilies |= blockAccessor.GetBlock(new BlockPos(x, surface + 1, z, 0), BlockLayersAccess.Solid).Code.Path.StartsWith("waterlily");
                    for (int number = 0; number < 5; number++)
                    {
                        // The column itself and the 4 beside it, because many stones lie on the bank.
                        (int stepX, int stepZ) = number == 4 ? (0, 0) : WaterBody.Sides[number];
                        for (int y = surface - 3; y <= surface + 2; y++)
                        {
                            Block? material = WaterDressing.GetChiselledMaterial(World.Api.World, new BlockPos(x + stepX, y, z + stepZ, 0));
                            hasStones |= material?.BlockMaterial == EnumBlockMaterial.Stone;
                            hasBranches |= material?.Code.Path == "debarkedlog-veryaged-ud";
                            hasFlatRocks |= WaterDressing.IsHalfRock(World.Api.World, new BlockPos(x + stepX, y, z + stepZ, 0));
                        }
                    }

                    bool isWoodInColumn = false;
                    bool isWoodAbove = false;
                    for (int y = GetGround(x, z) + 1; y <= surface + SpanSearch.HeightsToTry; y++)
                    {
                        BlockPos position = new BlockPos(x, y, z, 0);
                        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
                        bool isWood = block.Code.Path.StartsWith("log-placed") || TreeRoot.IsRoot(blockAccessor, position);
                        isWoodInColumn |= isWood && y <= surface;

                        // The bark of a stump runs upwards, and that of a log to the side.
                        bool isStump = y <= surface && WaterDressing.GetChiselledMaterial(World.Api.World, position)?.Code.Path is { } bark
                            && bark.StartsWith("logquad-placed") && bark.EndsWith("-ud");
                        hasStump |= isStump;
                        if (isStump && body.IsRunning && body.GetWidth(x, z, 7) < 7)
                        {
                            // Whole rocks of Wildwood's boulders count as ground in this test. But the water is still in them.
                            int level = surface;
                            HashSet<(int X, int Z)> withWater = Enumerable.Range(0, 17 * 17)
                                .Select(number => (X: x + number % 17 - 8, Z: z + number / 17 - 8)).Where(column => IsWet(column.X, level, column.Z)).ToHashSet();
                            int width = new WaterBody(body.Kind, withWater).GetWidth(x, z, 7);
                            output.WriteLine("Stump at ={0} {1} ={2}: {3} wide without the columns of Wildwood's stones, {4} with them.", x, y, z, body.GetWidth(x, z, 7), width);
                            if (width < 7)
                            {
                                problems.Add($"There is a stump in narrow water ({body.Kind}) at /tp ={x} {y} ={z}.");
                            }
                        }

                        isWoodAbove |= y > surface && block.Code.Path.StartsWith("log-placed");
                        if (isWood && y <= surface && !IsWet(x, y, z))
                        {
                            problems.Add($"There is no water around the wood at /tp ={x} {y} ={z}.");
                        }
                    }

                    hasWoodInside |= isWoodInColumn;
                    hasLogAcross |= isWoodAbove && !isWoodInColumn;
                }

                WaterCounts old = counts.GetValueOrDefault(body.Kind) ?? new WaterCounts(0, 0, 0, 0, 0, 0, 0, 0);
                counts[body.Kind] = new WaterCounts(
                    old.Waters + 1,
                    old.WithLogAcross + (hasLogAcross ? 1 : 0),
                    old.WithWoodInside + (hasWoodInside ? 1 : 0),
                    old.WithStones + (hasStones ? 1 : 0),
                    old.WithBranches + (hasBranches ? 1 : 0),
                    old.WithLilies + (hasLilies ? 1 : 0),
                    old.WithFlatRocks + (hasFlatRocks ? 1 : 0),
                    old.WithStump + (hasStump ? 1 : 0));
                if (hasLogAcross || hasWoodInside)
                {
                    (int x, int z) = body.FirstColumn;
                    output.WriteLine("{0} at /tp ={1} {2} ={3}: log across {4}, wood inside {5}", body.Kind, x, GetGround(x, z) + 5, z, hasLogAcross, hasWoodInside);
                }
            }
        }

        // Lakes, creeks and rivers are counted once for each chunk that they touch.
        foreach ((WaterKind kind, WaterCounts count) in counts)
        {
            output.WriteLine("{0}: {1}", kind, count);
        }

        ClimateCondition climate = blockAccessor.GetClimateAt(World.Spawn, EnumGetClimateMode.WorldGenValues);
        output.WriteLine("At the spawn it is {0:F1} °C with a rainfall of {1:F2}.", climate.Temperature, climate.Rainfall);

        // The game makes springs in cliffs. None may stay in Wildwood's own rocks, which were dry when they were built.
        int rockColumns = 0;
        foreach ((int x, int z, RockColumn rock) in rocks)
        {
            bool isInLand = x / chunkSize >= firstChunkX && x / chunkSize < firstChunkX + side
                && z / chunkSize >= firstChunkZ && z / chunkSize < firstChunkZ + side;
            rockColumns += isInLand ? 1 : 0;
            for (int y = rock.Ground; isInLand && y <= rock.Top; y++)
            {
                if (IsWet(x, y, z) && blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Solid).Id == 0)
                {
                    problems.Add($"There is water in one of Wildwood's rocks at /tp ={x} {y} ={z}.");
                }
            }
        }

        output.WriteLine("Looked for springs in {0} columns of Wildwood's rocks.", rockColumns);
        Assert.True(rockColumns > 0, "No rock notes were seen, so the springs were not checked.");
        output.WriteLine("{0} columns of flowing water:\n{1}", flowing.Count, string.Join("\n", flowing.Take(40)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        WaterCounts none = new WaterCounts(0, 0, 0, 0, 0, 0, 0, 0);
        WaterCounts creeks = counts.GetValueOrDefault(WaterKind.Creek) ?? none;
        Assert.True(creeks.Waters < 20 || creeks.WithBranches <= creeks.Waters / 3, $"{creeks.WithBranches} of {creeks.Waters} chunks at creeks have branches.");
        Assert.True(counts.Values.Sum(count => count.WithFlatRocks) > 0, "There are no flat rocks at the water.");
        WaterCounts ponds = counts.GetValueOrDefault(WaterKind.Pond) ?? none;
        Assert.True(ponds.WithLogAcross <= Math.Max(2, ponds.Waters / 10), $"{ponds.WithLogAcross} of {ponds.Waters} ponds have a log across.");
        Assert.True(ponds.Waters < 20 || ponds.WithWoodInside > 0, $"None of {ponds.Waters} ponds has wood in the water.");
        Assert.True(ponds.Waters < 20 || ponds.WithStones > ponds.Waters / 2, $"Only {ponds.WithStones} of {ponds.Waters} ponds have stones.");
        Assert.True(ponds.Waters < 20 || ponds.WithBranches > ponds.Waters / 4, $"Only {ponds.WithBranches} of {ponds.Waters} ponds have branches.");
        CheckLog();
    }

    /// <summary>
    /// A block that Wildwood places at the water, up to 3 blocks away, or null. Muddy gravel does not count,
    /// because the game makes lake beds of it.
    /// </summary>
    private string? FindOurThingNear(BlockPos middle)
    {
        const int size = 7;
        for (int number = 0; number < size * size * size; number++)
        {
            BlockPos position = middle.AddCopy(number % size - 3, number / size % size - 3, number / size / size - 3);
            Block block = World.Api.World.BlockAccessor.GetBlock(position, BlockLayersAccess.Solid);
            if (block.FirstCodePart() == "chiseledblock" ||block.Code.Path.StartsWith("log-placed"))
            {
                return $"{block.Code.Path} at ={position.X} {position.Y} ={position.Z}";
            }
        }

        return null;
    }

    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Den_and_pond_are_found()
    {
        LocateResult den = await Locate(LocateKind.Den);
        Assert.True(den.Place != null && den.Den != null, $"No den found. {den.Problem}");
        output.WriteLine("Found a {0}.", den.Den!.Name);
        LocateResult pond = await Locate(LocateKind.Pond);
        Assert.True(pond.Place != null, $"No pond found. {pond.Problem}");
        CheckLog();
    }

    // These two are rare, but the search has found both on this seed. The server log has the reason for each place.
    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Monolith_search_gives_an_answer()
    {
        CheckStone(await Locate(LocateKind.Monolith));
    }

    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Colossal_search_gives_an_answer()
    {
        CheckStone(await Locate(LocateKind.Colossal));
    }

    private void CheckStone(LocateResult result)
    {
        Assert.Null(result.Problem);
        Assert.True(result.Place != null, "No stone found, but there is one on this seed.");
        CheckLog();
    }

    /// <summary>A colossal stone has thick roots, and water or an ancient tree beside it. Nothing flows there.</summary>
    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Colossal_stone_has_a_magical_place_without_flowing_water()
    {
        LocateResult result = await Locate(LocateKind.Colossal);
        Assert.True(result.Place != null, "No colossal stone found, but there is one on this seed.");
        const int radius = 32;
        const int chunkSize = GlobalConstants.ChunkSize;
        await LoadAround(result.Place, 3);
        GiantNote? note = GiantNote.Find(World.Api, GiantKind.ColossalMonolith, result.Place.X / chunkSize, result.Place.Z / chunkSize);
        Assert.True(note != null, "The stone is not in the game's list of structures.");
        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        int roots = 0;
        int treeWood = 0;
        int waterBlocks = 0;
        List<string> flowing = new List<string>();
        for (int x = note!.X - radius; x <= note.X + radius; x++)
        {
            for (int z = note.Z - radius; z <= note.Z + radius; z++)
            {
                for (int y = note.Ground - 8; y <= note.Ground + 35; y++)
                {
                    BlockPos position = new BlockPos(x, y, z, 0);
                    roots += TreeRoot.HasName(blockAccessor, position, TreeRoot.AncientRootName) ? 1 : 0;
                    treeWood += TreeRoot.HasName(blockAccessor, position, TreeRoot.AncientTreeName) ? 1 : 0;
                    Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
                    waterBlocks += fluid.Id != 0 ? 1 : 0;
                    if (fluid.Code.Path.StartsWith("water-") && !fluid.Code.Path.StartsWith("water-still-7"))
                    {
                        flowing.Add($"{fluid.Code} at /tp ={x} {y} ={z}");
                    }
                }
            }
        }

        output.WriteLine(
            "Colossal stone at /tp ={0} {1} ={2}: {3} chiselled roots, {4} chiselled parts of a tree, {5} blocks of water.",
            note.X, note.Ground + 36, note.Z, roots, treeWood, waterBlocks);
        Assert.True(flowing.Count == 0, $"{flowing.Count} blocks of water flow:\n" + string.Join("\n", flowing.Take(20)));
        Assert.True(roots > 50, "The stone has no thick roots.");
        Assert.True(treeWood > 50 || waterBlocks > 15, "The stone has neither water nor an ancient tree beside it.");
        Assert.Contains(MagicalPlaces.Find(World.Api.WorldManager.GetMapChunk(note.ChunkX, note.ChunkZ)), place => place.Kind == MagicalKind.Colossal);
        CheckLog();
    }

    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Magical_pond_is_found_and_holds_its_water()
    {
        LocateResult result = await Locate(LocateKind.MagicPond);
        Assert.True(result.Place != null, $"No magical pond found. {result.Problem}");
        await LoadAround(result.Place!, 2);
        int[]? note = FindInChunksAround(result.Place!, mapChunk => mapChunk.GetModdata<int[]>(PondModSystem.MagicalNoteKey));
        Assert.True(note != null, "The magical pond has no note.");
        List<string> problems = new List<string>();
        CheckPond(new BlockPos(note![0], note[1], note[2], 0), problems);
        Assert.True(problems.Count == 0, string.Join("\n", problems));

        int chiselled = 0;
        for (int column = 0; column < 25 * 25; column++)
        {
            for (int up = -3; up <= 4; up++)
            {
                BlockPos position = new BlockPos(note[0] + column % 25 - 12, note[1] + up, note[2] + column / 25 - 12, 0);
                chiselled += World.Api.World.BlockAccessor.GetBlock(position).FirstCodePart() == "chiseledblock" ? 1 : 0;
            }
        }

        output.WriteLine("{0} chiselled blocks around it.", chiselled);
        Assert.True(chiselled >= 5, "The magical pond has no small boulders.");
        CheckLog();
    }

    /// <summary>Visits some magical ponds near the spawn, lists what is special about them, and checks that they are closed.</summary>
    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Magical_ponds_differ_and_hold_their_water()
    {
        const int wantedPonds = 8;
        const int mostPlaces = 60;
        const int chunkSize = GlobalConstants.ChunkSize;
        const int range = 5 * MagicalPondSites.SquareSize;
        long worldSeed = World.Api.WorldManager.Seed;
        int spawnX = World.Spawn.X / chunkSize;
        int spawnZ = World.Spawn.Z / chunkSize;
        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        List<PondFeatures> found = new List<PondFeatures>();
        List<string> problems = new List<string>();
        int places = 0;
        IEnumerable<(int X, int Z)> candidates =
            from x in Enumerable.Range(spawnX - range, 2 * range)
            from z in Enumerable.Range(spawnZ - range, 2 * range)
            where MagicalPondSites.IsCandidate(worldSeed, x, z)
            orderby (x - spawnX) * (x - spawnX) + (z - spawnZ) * (z - spawnZ)
            select (x, z);
        foreach ((int chunkX, int chunkZ) in candidates.Take(mostPlaces))
        {
            if (found.Count == wantedPonds)
            {
                break;
            }

            places++;
            await LoadLand(chunkX, chunkZ, chunkX, chunkZ);
            IMapChunk mapChunk = World.Api.WorldManager.GetMapChunk(chunkX, chunkZ);
            if (mapChunk.GetModdata<int[]>(PondModSystem.MagicalNoteKey) is not { } note)
            {
                continue;
            }

            await LoadLand(chunkX - 1, chunkZ - 1, chunkX + 1, chunkZ + 1);
            PondFeatures features = PondFeatures.FromNote(mapChunk.GetModdata<int[]>(PondModSystem.FeaturesNoteKey));
            found.Add(features);
            int waterDepth = 0;
            int glowworms = 0;
            string weapon = "none";
            for (int column = 0; column < 27 * 27; column++)
            {
                (int x, int z) = (note[0] + column % 27 - 13, note[2] + column / 27 - 13);

                // From the surface down, until the water ends. Lakes in caves below it are not part of the pond.
                bool isPond = Math.Abs(x - note[0]) <= PondShape.Reach && Math.Abs(z - note[2]) <= PondShape.Reach;
                for (int up = 12; up >= -PondFeatures.LargestDepth - 1; up--)
                {
                    BlockPos position = new BlockPos(x, note[1] + up, z, 0);
                    Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
                    isPond &= up > 0 || fluid.Id != 0;
                    if (isPond && up <= 0)
                    {
                        waterDepth = Math.Max(waterDepth, 1 - up);
                        if (fluid.Code.Path is not ("water-still-7" or "lakeice"))
                        {
                            problems.Add($"{fluid.Code} flows at /tp ={x} {note[1] + up} ={z}.");
                        }
                    }

                    glowworms += blockAccessor.GetBlock(position, BlockLayersAccess.Solid).FirstCodePart() == "glowworms" ? 1 : 0;
                    weapon = OldWeapon.Find(blockAccessor, position) is { } stack
                        ? $"{stack.Collectible.Code.Path}, durability {stack.Collectible.GetRemainingDurability(stack)} of {stack.Collectible.GetMaxDurability(stack)}, at /tp ={x} {note[1] + up} ={z}"
                        : weapon;
                }
            }

            output.WriteLine("{0}, water {1} blocks deep, {2} glowworms, weapon: {3}", features, waterDepth, glowworms, weapon);
            CheckPond(new BlockPos(note[0], note[1], note[2], 0), problems);
            if (features.HasWeapon && weapon == "none")
            {
                problems.Add($"The weapon in the pond at /tp ={note[0]} {note[1]} ={note[2]} is gone.");
            }

            if (features.Depth > 0 && waterDepth < features.Depth)
            {
                problems.Add($"The pond at /tp ={note[0]} {note[1]} ={note[2]} is only {waterDepth} blocks deep.");
            }
        }

        output.WriteLine("{0} magical ponds at {1} possible places.", found.Count, places);
        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(20)));
        Assert.True(found.Count >= 3, "There are too few magical ponds near the spawn.");
        Assert.True(found.Distinct().Count() > 1, "All magical ponds are the same.");
        CheckLog();
    }

    /// <summary>
    /// Goes to the nearest places whose random numbers promise a weapon, until a pond really has one. The weapon must
    /// still be there after the land was saved, unloaded and loaded again.
    /// </summary>
    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Old_weapon_stays_at_the_bottom_of_a_deep_pond()
    {
        const int mostPlaces = 80;
        const int chunkSize = GlobalConstants.ChunkSize;
        const int range = 20 * MagicalPondSites.SquareSize;
        long worldSeed = World.Api.WorldManager.Seed;
        int spawnX = World.Spawn.X / chunkSize;
        int spawnZ = World.Spawn.Z / chunkSize;
        IEnumerable<(int X, int Z)> candidates =
            from x in Enumerable.Range(spawnX - range, 2 * range)
            from z in Enumerable.Range(spawnZ - range, 2 * range)
            where MagicalPondSites.IsCandidate(worldSeed, x, z) && PondFeatures.Choose(worldSeed, x, z).HasWeapon
            orderby (x - spawnX) * (x - spawnX) + (z - spawnZ) * (z - spawnZ)
            select (x, z);
        int places = 0;
        int withoutWeapon = 0;
        foreach ((int chunkX, int chunkZ) in candidates.Take(mostPlaces))
        {
            places++;
            await LoadLand(chunkX, chunkZ, chunkX, chunkZ);
            IMapChunk mapChunk = World.Api.WorldManager.GetMapChunk(chunkX, chunkZ);
            PondFeatures features = PondFeatures.FromNote(mapChunk.GetModdata<int[]>(PondModSystem.FeaturesNoteKey));
            if (!features.HasWeapon)
            {
                // Above a cave, the pond is not deep. A deep one without its weapon had no rock to lean it on.
                withoutWeapon += features.Depth > 0 ? 1 : 0;
                continue;
            }

            int[] note = mapChunk.GetModdata<int[]>(PondModSystem.MagicalNoteKey);
            (BlockPos Position, ItemStack Stack)? before = FindWeapon(note);
            Assert.True(before != null, $"The weapon in the pond at /tp ={note[0]} {note[1]} ={note[2]} is missing.");
            BlockPos position = before!.Value.Position;
            output.WriteLine("{0} at /tp ={1} {2} ={3}, {4} blocks below the surface", before.Value.Stack.Collectible.Code, position.X, position.Y, position.Z, note[1] - position.Y);
            Block fluid = World.Api.World.BlockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
            Assert.Equal("water-still-7", fluid.Code.Path);

            await World.SaveNow();
            World.Api.WorldManager.UnloadChunkColumn(chunkX, chunkZ);
            await World.Ticks(60);
            Assert.True(World.Api.WorldManager.GetChunk(chunkX, position.Y / chunkSize, chunkZ) == null, "The land was not unloaded, so nothing is tested.");
            await LoadLand(chunkX, chunkZ, chunkX, chunkZ);
            (BlockPos Position, ItemStack Stack)? after = FindWeapon(note);
            Assert.True(after != null, "The weapon is gone after the land was loaded again.");
            Assert.Equal(before.Value.Stack.Collectible.Code, after!.Value.Stack.Collectible.Code);
            Assert.Equal(position, after.Value.Position);
            output.WriteLine("Found at place {0}. {1} deep ponds had no room for their weapon.", places, withoutWeapon);
            CheckLog();
            return;
        }

        Assert.Fail($"None of {places} places that promise a weapon has one. {withoutWeapon} of them have a deep pond.");
    }

    private (BlockPos Position, ItemStack Stack)? FindWeapon(int[] pond)
    {
        for (int x = pond[0] - PondShape.Reach; x <= pond[0] + PondShape.Reach; x++)
        {
            for (int z = pond[2] - PondShape.Reach; z <= pond[2] + PondShape.Reach; z++)
            {
                for (int y = pond[1] - PondFeatures.LargestDepth - 1; y <= pond[1]; y++)
                {
                    BlockPos position = new BlockPos(x, y, z, 0);
                    if (OldWeapon.Find(World.Api.World.BlockAccessor, position) is { } stack)
                    {
                        return (position, stack);
                    }
                }
            }
        }

        return null;
    }

    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Medium_trunk_is_found_and_a_player_can_walk_through()
    {
        await CheckTrunk(LocateKind.Trunk);
    }

    // Giant trunks are as rare as giant stumps, but this seed has one near the spawn.
    [AtlasScenario(TimeoutMs = 1_800_000)]
    public async Task Giant_trunk_can_be_walked_through()
    {
        await CheckTrunk(LocateKind.GiantTrunk);
    }

    private async Task CheckTrunk(LocateKind kind)
    {
        LocateResult result = await Locate(kind);
        Assert.True(result.Place != null, $"No trunk found. {result.Problem}");
        await LoadAround(result.Place!, 2);
        HollowTrunkNote? note = FindInChunksAround(result.Place, HollowTrunkNote.Find);
        Assert.True(note != null, "The trunk has no note.");
        output.WriteLine("{0}, {1:F0} blocks long, seen from /tp ={2} {3} ={4}", note!.Size.Name, note.LengthInBlocks, result.Place.X, result.Place.Y, result.Place.Z);

        // From the middle to both ends. On the way, one block up or down is fine.
        int start = Enumerable.Range(result.Place.Y - 6, 13).FirstOrDefault(feet => HasRoom(note.MiddleX, feet, note.MiddleZ, HighestStep));
        Assert.True(start > 0, "There is no room for a player in the middle of the trunk.");
        foreach (int side in new[] { -1, 1 })
        {
            int feet = start;
            for (double along = 0; along <= note.LengthInBlocks / 2 + 1; along += 0.25)
            {
                double x = note.MiddleX + side * along * Math.Cos(note.Direction);
                double z = note.MiddleZ + side * along * Math.Sin(note.Direction);
                int next = Enumerable.Range(feet - 1, 3).FirstOrDefault(height => HasRoom(x, height, z, HighestStep));
                Assert.True(next > 0, $"The way through the trunk is blocked at /tp ={x:F1} {feet} ={z:F1}, {side * along} blocks from its middle.");
                feet = next;
            }
        }

        CheckTrunkWood(note, result.Place.Y);
        CheckLog();
    }

    /// <summary>Lists the materials and the plants of a trunk, and checks what its chiselled blocks drop.</summary>
    private void CheckTrunkWood(HollowTrunkNote note, int height)
    {
        IWorldAccessor game = World.Api.World;
        foreach (string code in new[]
            { "debarkedlog-veryaged-ns", "debarkedlog-rotten-ns", "debarkedlog-veryrotten-ns", "soil-compost-none", "forestfloor-0", "forestfloor-1", "forestfloor-2" })
        {
            if (game.GetBlock(new AssetLocation(code)) == null)
            {
                output.WriteLine("FALLBACK: the game has no block {0}, so the trunk uses another one.", code);
            }
        }

        Dictionary<string, int> materials = new Dictionary<string, int>();
        Dictionary<string, int> plants = new Dictionary<string, int>();
        Dictionary<string, int> drops = new Dictionary<string, int>();
        void Count(Dictionary<string, int> counts, string name) => counts[name] = counts.GetValueOrDefault(name) + 1;
        string Show(Dictionary<string, int> counts) => string.Join(", ", counts.OrderByDescending(count => count.Value).Select(count => $"{count.Value} {count.Key}"));
        int reach = (int)(note.LengthInBlocks / 2) + 5;
        for (int offsetX = -reach; offsetX <= reach; offsetX++)
        {
            for (int offsetZ = -reach; offsetZ <= reach; offsetZ++)
            {
                // Only what lies in the trunk or right beside it.
                double across = offsetZ * Math.Cos(note.Direction) - offsetX * Math.Sin(note.Direction);
                if (Math.Abs(across) > note.Size.OuterRadius + 1)
                {
                    continue;
                }

                for (int y = height - 8; y <= height + 12; y++)
                {
                    BlockPos position = new BlockPos((int)note.MiddleX + offsetX, y, (int)note.MiddleZ + offsetZ, 0);
                    Block block = game.BlockAccessor.GetBlock(position, BlockLayersAccess.Solid);
                    if (TreeRoot.HasName(game.BlockAccessor, position, TreeRoot.HollowTrunkName))
                    {
                        Count(materials, WaterDressing.GetChiselledMaterial(game, position)?.Code.Path ?? "nothing");
                        ItemStack[] stacks = block.GetDrops(game, position, null);
                        Count(drops, stacks.Length == 0 ? "nothing" : string.Join(" and ", stacks.Select(stack => $"{stack.StackSize} {stack.Collectible.Code.Path}")));
                    }
                    else if (block.FirstCodePart() is "mushroom" or "loosestick" or "loosestones" or "fern" or "tallgrass")
                    {
                        Count(plants, block.FirstCodePart());
                    }
                }
            }
        }

        output.WriteLine("First materials of the chiselled blocks: {0}", Show(materials));
        output.WriteLine("They drop: {0}", Show(drops));
        output.WriteLine("On the floor and around the trunk: {0}", Show(plants));
        Assert.True(drops.GetValueOrDefault("1 log-placed-aged-ud") > 0, "No block of the trunk drops an aged log.");
        Assert.True(drops.Keys.All(drop => drop is "1 log-placed-aged-ud" or "nothing"), "A block of the trunk drops something else than one aged log.");
        Assert.True(note.Size == TrunkSize.Medium || plants.Count > 0, "Nothing lies or grows on the floor of the giant trunk.");
    }

    private Task LoadAround(BlockPos place, int chunksAround)
    {
        int chunkX = place.X / GlobalConstants.ChunkSize;
        int chunkZ = place.Z / GlobalConstants.ChunkSize;
        return LoadLand(chunkX - chunksAround, chunkZ - chunksAround, chunkX + chunksAround, chunkZ + chunksAround);
    }

    /// <summary>What the nearest of the 5 x 5 chunks around a place has, or null.</summary>
    private T? FindInChunksAround<T>(BlockPos place, System.Func<IMapChunk, T?> find)
        where T : class
    {
        return Enumerable.Range(0, 25)
            .Select(number => (X: number % 5 - 2, Z: number / 5 - 2))
            .OrderBy(offset => offset.X * offset.X + offset.Z * offset.Z)
            .Select(offset => find(World.Api.WorldManager.GetMapChunk(place.X / GlobalConstants.ChunkSize + offset.X, place.Z / GlobalConstants.ChunkSize + offset.Z)))
            .FirstOrDefault(found => found != null);
    }

    /// <summary>True if a player who stands here touches nothing solid.</summary>
    /// <param name="step">The player steps over things that are at most this high.</param>
    private bool HasRoom(double x, int feet, double z, double step = 0)
    {
        const double halfWidth = 0.3;
        const double height = 1.85;
        IBlockAccessor blockAccessor = World.Api.World.BlockAccessor;
        for (int blockX = (int)(x - halfWidth); blockX <= (int)(x + halfWidth); blockX++)
        {
            for (int blockZ = (int)(z - halfWidth); blockZ <= (int)(z + halfWidth); blockZ++)
            {
                for (int y = feet; y < feet + height; y++)
                {
                    BlockPos position = new BlockPos(blockX, y, blockZ, 0);
                    foreach (Cuboidf box in blockAccessor.GetBlock(position).GetCollisionBoxes(blockAccessor, position) ?? Array.Empty<Cuboidf>())
                    {
                        bool touchesX = blockX + box.X1 < x + halfWidth && blockX + box.X2 > x - halfWidth;
                        bool touchesZ = blockZ + box.Z1 < z + halfWidth && blockZ + box.Z2 > z - halfWidth;
                        bool touchesY = y + box.Y1 < feet + height && y + box.Y2 > feet + step;
                        if (touchesX && touchesZ && touchesY)
                        {
                            return false;
                        }
                    }
                }
            }
        }

        return true;
    }
}
