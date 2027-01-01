using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Second step, right after the trees have grown: fallen logs, stumps with roots, dead trunks,
/// and logs that lie across rivers and deep gaps. It also calls WaterDressing for all ponds, lakes and rivers.
/// It runs after the trees so that it can use the same kind of wood.
/// </summary>
public class FallenWoodModSystem : ModSystem
{
    // Average numbers per chunk (32 x 32 blocks) in dense forest. Many attempts find no
    // suitable spot, so the real numbers are lower.
    private const float FallenLogsPerChunk = 2f;
    private const float RottenLogsPerChunk = 0.9f;
    private const float SmallStumpsPerChunk = 0.6f;
    private const float LargeStumpsPerChunk = 0.6f;
    private const float DeadTrunksPerChunk = 0.45f;

    // How hard a chunk searches for a place for a log across water. WaterBody decides which chunks do.
    private const int WaterSearchAttempts = 16;

    // Chance that a chunk with a ravine searches there. An attempt takes longer, so there are fewer.
    private const float RavineSearchChance = 0.6f;
    private const int RavineSearchAttempts = 4;

    // Free distance in blocks between two bridges of the same kind.
    private const int DistanceBetweenRiverBridges = 48;
    private const int DistanceBetweenStillWaterBridges = 120;
    private const int DistanceBetweenRavineBridges = 100;

    // Decides which chunks in a city may have a log bridge, see MonolithSites.GetRandomNumber.
    private const int LogBridgeQuestion = 601;

    // To find water and ravines, look at every 4th column in both directions.
    private const int GapSearchStep = 4;

    // A ravine has ground this much higher on both sides, within this many blocks.
    private const int SmallestRavineDepth = 8;
    private const int WidestRavineSide = 32;

    // Inside a grove there are up to this many times more props.
    private const float GroveMultiplier = 2f;

    // Chance that a fallen log is an ancient tree, which is 2 x 2 blocks thick.
    private const float AncientLogChance = 0.25f;

    // Chance that an ancient log is sunk one block into the ground. The others lie on top,
    // with half blocks of soil along their sides.
    private const float SunkAncientLogChance = 0.65f;

    // Chance that the trunk of an uprooted tree broke in two. How many fallen trees are uprooted is
    // in the settings.
    private const float BrokenUprootedTreeChance = 0.35f;

    // Chance that half a block of soil stays at each place along the edge of the pit.
    private const float HalfBlockInPitChance = 0.6f;

    // The root plate stands directly before the first block of the trunk, which is position 0.
    private const int PlatePosition = -1;

    // Chance per block along a log that half a block of soil lies beside it.
    private const float SoilBesideAncientLogChance = 0.8f;
    private const float SoilBesideThinLogChance = 0.35f;

    // Chance that wood is grey and weathered instead of the local kind.
    private const float AgedWoodChance = 0.35f;

    // Chance that a log across a river or ravine is 2 x 2 blocks thick. The others are 1 x 1.
    // If the chosen thickness does not fit somewhere, the other one is tried there.
    private const float ThickBridgeChance = 0.3f;

    // Chance for moss on each open face of the wood.
    private const float WoodMossAmount = 0.65f;

    // Free, firm ground needed beside and behind a fallen log, in blocks.
    private const int GroundMargin = 2;

    // Chances per block around a large stump: a whole root log, or only half a block of root.
    private const float RootLogChance = 0.3f;
    private const float HalfRootChance = 0.35f;

    // Chance that a small stump has roots, and the chance for each of its 4 sides then.
    private const float SmallStumpRootsChance = 0.5f;
    private const float SmallStumpRootChance = 0.4f;

    // How far logs can reach out of their chunk: over the whole neighbour chunk, with some spare
    // blocks. The game does not allow writing any further.
    private const int LongestReach = ForestWorld.ChunkSize + 2;

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private LCGRandom random = null!;
    private WaterDressing waterDressing = null!;
    private WildwoodConfig config = null!;
    private bool hasLoggedError;

    private BridgeMemory riverBridges = new BridgeMemory();
    private BridgeMemory stillWaterBridges = new BridgeMemory();
    private BridgeMemory ravineBridges = new BridgeMemory();

    /// <summary>The three directions a log block can have.</summary>
    private sealed record LogBlocks(Block Upright, Block NorthSouth, Block WestEast);

    // Log blocks for each kind of wood, for example "oak".
    private readonly Dictionary<string, LogBlocks> logBlocksByWood = new Dictionary<string, LogBlocks>();

    // Kind of wood for each block of a living tree trunk.
    private readonly Dictionary<int, string> woodByTrunkBlock = new Dictionary<int, string>();

    private Block? rottenLogWest;
    private Block? rottenLogMiddle;
    private Block? rottenLogEast;

    // The game's block for everything made with a chisel. The game has no half blocks of log.
    private Block? chiselledBlock;

    // Soil without grass, for the root plates of uprooted trees.
    private Block? bareSoil;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // The game grows its trees at 0.5 and calculates the sunlight at 0.95. This step goes in between.
    public override double ExecuteOrder()
    {
        return 0.55;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.Vegetation, "standard");
        TreeRoot.StartChangingDrops();
        TreeFelling.Start(api);
    }

    public override void Dispose()
    {
        TreeRoot.StopChangingDrops();
        TreeFelling.Stop();
    }

    private void Initialize()
    {
        random = new LCGRandom(serverApi.WorldManager.Seed + 53001);
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        waterDressing = new WaterDressing(serverApi, blockAccessor, forestWorld, config);
        riverBridges = new BridgeMemory();
        stillWaterBridges = new BridgeMemory();
        ravineBridges = new BridgeMemory();

        logBlocksByWood.Clear();
        woodByTrunkBlock.Clear();
        foreach (Block block in serverApi.World.Blocks)
        {
            if (block?.Code == null || block.Code.Domain != "game")
            {
                continue;
            }

            // Upright trunks of living trees look like "log-grown-oak-ud" (ud = up and down).
            bool isTrunk = block.FirstCodePart() == "log"
                && block.Variant["type"] == "grown"
                && block.Variant["rotation"] == "ud";
            if (!isTrunk)
            {
                continue;
            }

            // Use "log-placed" blocks. With "log-grown" the game would treat these logs
            // as part of a tree when somebody cuts one down nearby.
            string wood = block.Variant["wood"];
            Block? upright = serverApi.World.GetBlock(new AssetLocation("log-placed-" + wood + "-ud"));
            Block? northSouth = serverApi.World.GetBlock(new AssetLocation("log-placed-" + wood + "-ns"));
            Block? westEast = serverApi.World.GetBlock(new AssetLocation("log-placed-" + wood + "-we"));
            if (upright != null && northSouth != null && westEast != null)
            {
                logBlocksByWood[wood] = new LogBlocks(upright, northSouth, westEast);
                woodByTrunkBlock[block.Id] = wood;
            }
        }

        if (logBlocksByWood.Count == 0)
        {
            Mod.Logger.Warning("No log blocks found, so there will be no fallen logs.");
        }

        rottenLogWest = forestWorld.FindBlock("rottenlog-west");
        rottenLogMiddle = forestWorld.FindBlock("rottenlog-mid");
        rottenLogEast = forestWorld.FindBlock("rottenlog-east");
        chiselledBlock = forestWorld.FindBlock("chiseledblock");
        bareSoil = forestWorld.FindBlock("soil-medium-none");
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        if (forestWorld == null)
        {
            return;
        }

        try
        {
            PlaceWood(forestWorld, request);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Placing fallen wood failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void PlaceWood(ForestWorld world, IChunkColumnGenerateRequest request)
    {
        blockAccessor.BeginColumn();
        IMapChunk mapChunk = request.Chunks[0].MapChunk;
        int startX = request.ChunkX * ForestWorld.ChunkSize;
        int startZ = request.ChunkZ * ForestWorld.ChunkSize;
        int middleX = startX + ForestWorld.ChunkSize / 2;
        int middleZ = startZ + ForestWorld.ChunkSize / 2;

        int middleHeight = world.GetGroundHeight(middleX, middleZ);
        if (middleHeight == ForestWorld.UnknownHeight)
        {
            return;
        }

        float forestDensity = world.GetForestDensity(mapChunk, middleX, middleHeight, middleZ);
        random.InitPositionSeed(request.ChunkX, request.ChunkZ);
        world.LoadNearbyStructures(request.ChunkX, request.ChunkZ, LongestReach);
        float groveBonus = 1f + (GroveMultiplier - 1f) * world.GetGroveStrength(middleX, middleZ);
        float amount = forestDensity * groveBonus;
        List<string> localWoods = FindLocalWoods(world, startX, startZ);
        List<WaterBody> waters = WaterBody.FindAll(startX, startZ, (x, z) => HasWaterOnGround(world, x, z));
        if (forestDensity <= 0f || logBlocksByWood.Count == 0)
        {
            DressWaters(mapChunk, startX, startZ, waters, localWoods);
            return;
        }

        SaveTrunkCounts(mapChunk, localWoods);

        // Rivers and gaps come first, because good places for those logs are rare.
        // They don't get the grove bonus, or there would be far too many.
        PlaceBridge(world, startX, startZ, waters, localWoods);
        DressWaters(mapChunk, startX, startZ, waters, localWoods);

        // No trees in this chunk means there is nothing that could have fallen over on land.
        if (localWoods.Count == 0)
        {
            return;
        }

        int fallenLogCount = GameMath.RoundRandom(random, FallenLogsPerChunk * amount * (float)config.FallenLogAmount);
        for (int log = 0; log < fallenLogCount; log++)
        {
            (int x, int z) = ChooseColumn(startX, startZ);
            TryPlaceFallenLog(world, startX, startZ, x, z, ChooseWood(localWoods));
        }

        int largeStumpCount = GameMath.RoundRandom(random, LargeStumpsPerChunk * amount * (float)config.StumpAmount);
        for (int stump = 0; stump < largeStumpCount; stump++)
        {
            (int x, int z) = ChooseColumn(startX, startZ);
            int size = 2 + random.NextInt(2);
            TryPlaceStump(world, x, z, size, ChooseWood(localWoods));
        }

        int smallStumpCount = GameMath.RoundRandom(random, SmallStumpsPerChunk * amount * (float)config.StumpAmount);
        for (int stump = 0; stump < smallStumpCount; stump++)
        {
            (int x, int z) = ChooseColumn(startX, startZ);
            TryPlaceStump(world, x, z, 1, ChooseWood(localWoods));
        }

        int deadTrunkCount = GameMath.RoundRandom(random, DeadTrunksPerChunk * amount * (float)config.DeadTrunkAmount);
        for (int trunk = 0; trunk < deadTrunkCount; trunk++)
        {
            (int x, int z) = ChooseColumn(startX, startZ);
            TryPlaceDeadTrunk(world, x, z, ChooseWood(localWoods));
        }

        int rottenLogCount = GameMath.RoundRandom(random, RottenLogsPerChunk * amount * (float)config.RottenLogAmount);
        for (int log = 0; log < rottenLogCount; log++)
        {
            (int x, int z) = ChooseColumn(startX, startZ);
            TryPlaceRottenLog(world, x, z);
        }
    }

    // ------------------------------------------------------------------ Choosing wood and places

    /// <summary>
    /// Lists the wood of every trunk in this chunk. Common trees appear more often in the list,
    /// so a random pick from it follows the real mix of trees.
    /// </summary>
    private List<string> FindLocalWoods(ForestWorld world, int startX, int startZ)
    {
        List<string> woods = new List<string>();
        for (int x = startX; x < startX + ForestWorld.ChunkSize; x++)
        {
            for (int z = startZ; z < startZ + ForestWorld.ChunkSize; z++)
            {
                int ground = world.GetGroundHeight(x, z);
                if (ground == ForestWorld.UnknownHeight)
                {
                    continue;
                }

                // Two blocks above the ground is safely inside a trunk.
                Block block = blockAccessor.GetBlock(new BlockPos(x, ground + 2, z, 0), BlockLayersAccess.Solid);
                if (woodByTrunkBlock.TryGetValue(block.Id, out string? wood))
                {
                    woods.Add(wood);
                }
            }
        }

        return woods;
    }

    /// <summary>Writes down how many conifers and leafy trees stand here. The moss needs it later.</summary>
    private static void SaveTrunkCounts(IMapChunk mapChunk, List<string> localWoods)
    {
        int conifers = 0;
        foreach (string wood in localWoods)
        {
            conifers += ForestKind.IsConifer(wood) ? 1 : 0;
        }

        ForestWorld.SaveTrunkCounts(mapChunk, new TrunkCounts(conifers, localWoods.Count - conifers));
    }

    private LogBlocks ChooseWood(List<string> localWoods)
    {
        string wood = localWoods[random.NextInt(localWoods.Count)];
        bool wantsAgedWood = random.NextFloat() < AgedWoodChance;
        if (wantsAgedWood && logBlocksByWood.TryGetValue("aged", out LogBlocks? agedWood))
        {
            return agedWood;
        }

        return logBlocksByWood[wood];
    }

    private (int X, int Z) ChooseColumn(int startX, int startZ)
    {
        int x = startX + random.NextInt(ForestWorld.ChunkSize);
        int z = startZ + random.NextInt(ForestWorld.ChunkSize);
        return (x, z);
    }

    /// <summary>
    /// Ground height for wood on land. Unknown where there is water, a structure or a cave opening.
    /// </summary>
    private static int GetDryGround(ForestWorld world, int x, int z)
    {
        int ground = world.GetGroundHeight(x, z);
        if (ground == ForestWorld.UnknownHeight)
        {
            return ForestWorld.UnknownHeight;
        }

        bool isUsable = !world.HasFluid(x, ground + 1, z)
            && world.HasSolidGround(x, ground, z)
            && world.IsFreeOfStructures(x, ground + 1, z);
        return isUsable ? ground : ForestWorld.UnknownHeight;
    }

    // ------------------------------------------------------------------ Logs on the ground

    private void TryPlaceFallenLog(ForestWorld world, int startX, int startZ, int x, int z, LogBlocks wood)
    {
        bool alongX = random.NextFloat() < 0.5f;
        bool isAncient = random.NextFloat() < AncientLogChance;
        bool wantsSunk = random.NextFloat() < SunkAncientLogChance;
        int thickness = isAncient ? 2 : 1;
        int length = isAncient ? 8 + random.NextInt(6) : 4 + random.NextInt(5);

        // Look at the ground below the log, and at a margin on all sides of it.
        int lowestGround = int.MaxValue;
        int highestGround = 0;
        int lowestMargin = int.MaxValue;
        for (int along = -GroundMargin; along < length + GroundMargin; along++)
        {
            for (int across = -GroundMargin; across < thickness + GroundMargin; across++)
            {
                (int columnX, int columnZ) = Step(x, z, alongX, along, across);
                int ground = GetDryGround(world, columnX, columnZ);
                if (ground == ForestWorld.UnknownHeight)
                {
                    return;
                }

                bool isBelowLog = along >= 0 && along < length && across >= 0 && across < thickness;
                if (isBelowLog)
                {
                    lowestGround = Math.Min(lowestGround, ground);
                    highestGround = Math.Max(highestGround, ground);
                }
                else
                {
                    lowestMargin = Math.Min(lowestMargin, ground);
                }
            }
        }

        // The ground below may differ by one block at most. The log then digs into the higher part,
        // so it never hangs in the air. Beside the log, the ground must not drop away.
        if (highestGround - lowestGround > 1 || lowestMargin < lowestGround - 1)
        {
            return;
        }

        // Sunk: the log replaces the top ground block. Not sunk: it lies on the lowest ground.
        // An ancient log without half blocks of soil beside it would look too light, so sink it.
        bool isSunk = isAncient && (wantsSunk || !CanPutSoilBeside(world, x, lowestGround, z));
        int logBottom = isSunk ? lowestGround : lowestGround + 1;

        // Some trees did not break off. The storm tore them out together with their roots.
        bool wantsUprooted = random.NextFloat() < (float)config.ShareOfFallenLogsWithRoots;
        if (wantsUprooted && TryPlaceUprootedTree(world, x, logBottom, z, alongX, length, thickness, lowestGround, wood))
        {
            return;
        }

        bool wasPlaced = TryPlaceLogBlocks(world, x, logBottom, z, alongX, length, thickness, wood);
        if (wasPlaced)
        {
            PlaceStumpNearLog(world, startX, startZ, x, z, alongX, length, thickness, wood);
        }
    }

    /// <summary>
    /// Places the stump the log broke off from, at the first suitable spot near the log.
    /// It works for logs on the ground and for logs across a river or ravine.
    /// </summary>
    /// <param name="startX">The first column of the chunk that is being generated.</param>
    /// <param name="startZ">The first column of the chunk that is being generated.</param>
    private void PlaceStumpNearLog(ForestWorld world, int startX, int startZ, int x, int z, bool alongX, int length, int thickness, LogBlocks wood)
    {
        if (config.StumpAmount <= 0)
        {
            return;
        }

        foreach (StumpSpot spot in UprootedTree.GetStumpSpots(length, thickness))
        {
            (int stumpX, int stumpZ) = Step(x, z, alongX, spot.Along, spot.Across);

            // Only the 8 chunks around this one are ready to be changed. A long bridge can end near
            // their border, and then the stump and its roots would reach too far.
            bool isInReach = UprootedTree.IsStumpInReach(stumpX - startX, thickness, ForestWorld.ChunkSize)
                && UprootedTree.IsStumpInReach(stumpZ - startZ, thickness, ForestWorld.ChunkSize);
            if (isInReach && TryPlaceStump(world, stumpX, stumpZ, thickness, wood))
            {
                return;
            }
        }
    }

    // ------------------------------------------------------------------ Uprooted trees

    /// <summary>
    /// Places a tree that fell over with its roots: the roots stand up at the start of the trunk,
    /// and there is a shallow pit behind them. Some of these trunks are also broken in two.
    /// Everything is checked first. If one part has no room, nothing at all is placed.
    /// </summary>
    /// <param name="lowestGround">Height of the lowest ground below the trunk.</param>
    /// <returns>False if there is no room.</returns>
    private bool TryPlaceUprootedTree(ForestWorld world, int x, int bottom, int z, bool alongX, int length, int thickness, int lowestGround, LogBlocks wood)
    {
        // Step 1: the trunk, in one or two pieces.
        List<TrunkPiece> pieces = new List<TrunkPiece> { new TrunkPiece(0, 0, length) };
        if (random.NextFloat() < BrokenUprootedTreeChance)
        {
            pieces = UprootedTree.BreakTrunk(length, thickness, random.NextFloat);
        }

        foreach (TrunkPiece piece in pieces)
        {
            (int pieceX, int pieceZ) = Step(x, z, alongX, piece.Along, piece.Across);
            bool hasRoom = FindLogPositions(world, pieceX, bottom, pieceZ, alongX, piece.Length, thickness, allowRock: false) != null;
            if (!hasRoom || !LiesOnGround(world, pieceX, bottom, pieceZ, alongX, piece.Length, thickness))
            {
                return false;
            }
        }

        // Step 2: the root plate and the pit.
        List<(BlockPos Position, Block NewBlock)>? pit = PlanPit(world, x, z, alongX, thickness, lowestGround);
        if (pit == null)
        {
            return false;
        }

        List<(BlockPos Position, PlateBlock Root)>? plate = PlanRootPlate(world, x, bottom, z, alongX, thickness, lowestGround, pit);
        if (plate == null)
        {
            return false;
        }

        // Step 3: everything fits, so build it.
        foreach ((BlockPos position, Block newBlock) in pit)
        {
            blockAccessor.SetBlock(newBlock.Id, position);
            world.RemovePlant(position.X, position.Y + 1, position.Z);
        }

        foreach ((BlockPos position, PlateBlock root) in plate)
        {
            bool standsOnGround = root.Up == 0 && root.Back == 0;
            if (standsOnGround)
            {
                FillHalfBlockBelow(position.X, position.Y - 1, position.Z);
            }

            PlaceRootBlock(position, root, alongX, wood);
            world.RemovePlantBelow(position);
            world.RemovePlant(position.X, position.Y + 1, position.Z);
        }

        foreach (TrunkPiece piece in pieces)
        {
            (int pieceX, int pieceZ) = Step(x, z, alongX, piece.Along, piece.Across);
            TryPlaceLogBlocks(world, pieceX, bottom, pieceZ, alongX, piece.Length, thickness, wood);
        }

        return true;
    }

    /// <summary>
    /// True if no column below the log is lower than its bottom. A piece that is shifted sideways
    /// can otherwise hang over a small step in the ground.
    /// </summary>
    private static bool LiesOnGround(ForestWorld world, int x, int bottom, int z, bool alongX, int length, int thickness)
    {
        for (int along = 0; along < length; along++)
        {
            for (int across = 0; across < thickness; across++)
            {
                (int columnX, int columnZ) = Step(x, z, alongX, along, across);
                int ground = GetDryGround(world, columnX, columnZ);
                if (ground == ForestWorld.UnknownHeight || ground < bottom - 1)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Plans where the blocks of the roots go. The thick middle stands on the ground, and all other
    /// parts are connected to it.
    /// </summary>
    /// <returns>All blocks of the plate, or null if there is no room.</returns>
    private List<(BlockPos Position, PlateBlock Root)>? PlanRootPlate(ForestWorld world, int x, int bottom, int z, bool alongX, int thickness, int lowestGround, List<(BlockPos Position, Block NewBlock)> pit)
    {
        if (bareSoil == null || chiselledBlock == null)
        {
            return null;
        }

        int firstHeight = lowestGround + 1;
        List<(BlockPos Position, PlateBlock Root)> plate = new List<(BlockPos Position, PlateBlock Root)>();
        foreach (PlateBlock root in RootPlate.Create(thickness, bottom - firstHeight, random.NextFloat))
        {
            (int columnX, int columnZ) = Step(x, z, alongX, PlatePosition - root.Back, root.Across);
            int ground = GetDryGround(world, columnX, columnZ);
            if (ground == ForestWorld.UnknownHeight || ground > lowestGround + 1)
            {
                return null;
            }

            // Only the tips of the roots may reach over lower ground. The middle must not float.
            bool isBehindTrunk = root.Across >= 0 && root.Across < thickness && root.Back == 0;
            if (isBehindTrunk && ground < lowestGround)
            {
                return null;
            }

            BlockPos position = new BlockPos(columnX, firstHeight + root.Up, columnZ, 0);
            bool isInGround = position.Y <= ground;
            bool willBeDugOut = pit.Exists(pitBlock => pitBlock.Position.Equals(position));
            if (isInGround && !willBeDugOut)
            {
                // The ground is one block higher here, so this part of the roots is still buried.
                continue;
            }

            // Leave room above too, or the roots would cut through a standing tree.
            bool hasRoom = (isInGround || world.CanPlaceAt(position))
                && world.CanPlaceAt(position.UpCopy())
                && world.IsFreeOfStructures(position.X, position.Y, position.Z);
            if (!hasRoom)
            {
                return null;
            }

            plate.Add((position, root));
        }

        return plate;
    }

    /// <summary>Places one chiselled block of the root plate, turned the way the trunk lies.</summary>
    private void PlaceRootBlock(BlockPos position, PlateBlock root, bool alongX, LogBlocks wood)
    {
        List<uint> boxes = new List<uint>();
        bool hasWood = false;
        foreach (PlateBox box in root.Boxes)
        {
            hasWood |= !box.IsSoil;
        }

        // A block that is only soil must not have the log in its list, or it would drop one.
        Block[] materials = hasWood ? new[] { wood.Upright, bareSoil! } : new[] { bareSoil! };
        foreach (PlateBox box in root.Boxes)
        {
            int material = box.IsSoil && hasWood ? 1 : 0;

            // "Back" points away from the trunk, which is towards lower x or z. So count backwards.
            int near = 16 - box.Back2;
            int far = 16 - box.Back1;
            uint packedBox = alongX
                ? BlockEntityMicroBlock.ToUint(near, box.Up1, box.Across1, far, box.Up2, box.Across2, material)
                : BlockEntityMicroBlock.ToUint(box.Across1, box.Up1, near, box.Across2, box.Up2, far, material);
            boxes.Add(packedBox);
        }

        TreeRoot.TryPlace(blockAccessor, chiselledBlock!, position, materials, boxes);
    }

    /// <summary>
    /// Plans the hole the roots came out of: one block deep, on the side away from the trunk.
    /// With Terrain Slabs, some half blocks stay along its edge, so it does not look like a box.
    /// </summary>
    /// <returns>The ground blocks to change and what to put there, or null if digging is not possible here.</returns>
    private List<(BlockPos Position, Block NewBlock)>? PlanPit(ForestWorld world, int x, int z, bool alongX, int thickness, int lowestGround)
    {
        List<(BlockPos Position, Block NewBlock)> pit = new List<(BlockPos Position, Block NewBlock)>();
        Block air = serverApi.World.GetBlock(0);
        int overhang = UprootedTree.GetPitOverhang(thickness);
        int pitLength = thickness;
        int firstAlong = PlatePosition - pitLength;
        int lastAcross = thickness - 1 + overhang;

        // Also look at the columns around the pit. Water there would flow into it.
        for (int along = firstAlong - 1; along < PlatePosition; along++)
        {
            for (int across = -overhang - 1; across <= lastAcross + 1; across++)
            {
                (int columnX, int columnZ) = Step(x, z, alongX, along, across);
                int ground = GetDryGround(world, columnX, columnZ);
                if (ground == ForestWorld.UnknownHeight || Math.Abs(ground - lowestGround) > 1)
                {
                    return null;
                }

                BlockPos groundPosition = new BlockPos(columnX, ground, columnZ, 0);
                bool hasWaterBeside = world.HasFluid(columnX, lowestGround, columnZ);
                if (hasWaterBeside)
                {
                    return null;
                }

                bool isInsidePit = along >= firstAlong && across >= -overhang && across <= lastAcross;
                if (!isInsidePit)
                {
                    continue;
                }

                // CanDigAt refuses rock. The second check refuses to dig below a tree trunk.
                bool canDig = world.CanDigAt(groundPosition) && world.CanPlaceAt(groundPosition.UpCopy());
                if (!canDig)
                {
                    return null;
                }

                // Keep half a block in some places along the outer edge. Not where the ground is one
                // block higher, because the roots need that room.
                bool isAtSide = across == -overhang || across == lastAcross;
                bool isAtEdge = isAtSide || along == firstAlong;
                bool wantsHalfBlock = random.NextFloat() < HalfBlockInPitChance;
                Block? halfBlock = null;
                if (isAtEdge && wantsHalfBlock && ground <= lowestGround)
                {
                    Block groundBlock = blockAccessor.GetBlock(groundPosition, BlockLayersAccess.Solid);
                    halfBlock = world.FindHalfBlock(groundBlock);
                }

                pit.Add((groundPosition, halfBlock ?? air));
            }
        }

        return pit;
    }

    // ------------------------------------------------------------------ Shared by all logs

    private bool CanPutSoilBeside(ForestWorld world, int x, int ground, int z)
    {
        Block groundBlock = blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid);
        return world.FindHalfBlock(groundBlock) != null;
    }

    /// <summary>
    /// Places a lying log if every block of it has room. It may dig into loose ground.
    /// </summary>
    /// <param name="allowRock">True: it may also dig into rock. The rims of ravines are often bare rock.</param>
    /// <returns>False if something was in the way. Then nothing is placed.</returns>
    private bool TryPlaceLogBlocks(ForestWorld world, int x, int bottom, int z, bool alongX, int length, int thickness, LogBlocks wood, bool allowRock = false)
    {
        List<BlockPos>? positions = FindLogPositions(world, x, bottom, z, alongX, length, thickness, allowRock);
        if (positions == null)
        {
            return false;
        }

        PlaceLogBlocks(world, positions, x, bottom, z, alongX, length, thickness, wood);
        return true;
    }

    /// <summary>Lists all positions of a lying log, or returns null if something is in the way.</summary>
    private List<BlockPos>? FindLogPositions(ForestWorld world, int x, int bottom, int z, bool alongX, int length, int thickness, bool allowRock)
    {
        List<BlockPos> positions = new List<BlockPos>();
        for (int along = 0; along < length; along++)
        {
            for (int across = 0; across < thickness; across++)
            {
                (int blockX, int blockZ) = Step(x, z, alongX, along, across);
                for (int up = 0; up < thickness; up++)
                {
                    BlockPos position = new BlockPos(blockX, bottom + up, blockZ, 0);
                    bool hasRoom = world.CanPlaceAt(position) || world.CanDigAt(position, allowRock);
                    if (!hasRoom || !world.IsFreeOfStructures(blockX, bottom + up, blockZ))
                    {
                        return null;
                    }

                    positions.Add(position);
                }

                // Above the log there must be room too. Otherwise the log would saw through a
                // tree that stands on the ground that is dug away.
                if (!world.CanPlaceAt(new BlockPos(blockX, bottom + thickness, blockZ, 0)))
                {
                    return null;
                }
            }
        }

        return positions;
    }

    private void PlaceLogBlocks(ForestWorld world, List<BlockPos> positions, int x, int bottom, int z, bool alongX, int length, int thickness, LogBlocks wood)
    {
        Block logBlock = alongX ? wood.WestEast : wood.NorthSouth;
        PlaceBlocksWithMoss(world, positions, logBlock);

        float soilChance = thickness > 1 ? SoilBesideAncientLogChance : SoilBesideThinLogChance;
        for (int along = 0; along < length; along++)
        {
            for (int across = 0; across < thickness; across++)
            {
                (int blockX, int blockZ) = Step(x, z, alongX, along, across);
                world.RemovePlant(blockX, bottom + thickness, blockZ);
                FillHalfBlockBelow(blockX, bottom - 1, blockZ);
            }

            // Lay soil against both long sides, so the log looks as if it sank in over the years.
            foreach (int across in new[] { -1, thickness })
            {
                bool wantsSoil = random.NextFloat() < soilChance;
                (int sideX, int sideZ) = Step(x, z, alongX, along, across);
                if (wantsSoil)
                {
                    TryPlaceHalfSoil(world, sideX, bottom, sideZ);
                }
            }
        }
    }

    /// <summary>If the log lies on half a block, make that a full one. Otherwise there is a gap.</summary>
    private void FillHalfBlockBelow(int x, int y, int z)
    {
        BlockPos position = new BlockPos(x, y, z, 0);
        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        Block blockBelow = blockAccessor.GetBlock(new BlockPos(x, y - 1, z, 0), BlockLayersAccess.Solid);
        bool isHalfBlock = block.Id != 0
            && ForestWorld.IsGroundMaterial(block)
            && !ForestWorld.HasFullTop(block);
        if (isHalfBlock && ForestWorld.HasFullTop(blockBelow))
        {
            blockAccessor.SetBlock(blockBelow.Id, position);
        }
    }

    /// <summary>Puts half a block of the local soil on the ground, if the ground is exactly below it.</summary>
    private void TryPlaceHalfSoil(ForestWorld world, int x, int y, int z)
    {
        int ground = GetDryGround(world, x, z);
        if (ground != y - 1)
        {
            return;
        }

        Block groundBlock = blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid);
        Block? halfBlock = world.FindHalfBlock(groundBlock);
        BlockPos position = new BlockPos(x, y, z, 0);
        if (halfBlock != null && world.CanPlaceAt(position))
        {
            blockAccessor.SetBlock(halfBlock.Id, position);
            world.RemovePlant(x, y + 1, z);
        }
    }

    /// <summary>Moves from a start column along the log and across it.</summary>
    private static (int X, int Z) Step(int x, int z, bool alongX, int along, int across)
    {
        if (alongX)
        {
            return (x + along, z + across);
        }

        return (x + across, z + along);
    }

    private void PlaceBlocksWithMoss(ForestWorld world, List<BlockPos> positions, Block block)
    {
        foreach (BlockPos position in positions)
        {
            blockAccessor.SetBlock(block.Id, position);
            world.RemovePlantBelow(position);
        }

        // Moss comes after all blocks, because it needs to know which faces are still open.
        // Logs stay full blocks until the end, so their moss does not have to wait for the last step.
        foreach (BlockPos position in positions)
        {
            world.AddMoss(position, random, WoodMossAmount);
        }
    }

    // ------------------------------------------------------------------ Stumps

    /// <summary>
    /// Places a stump of 1 x 1, 2 x 2 or 3 x 3 logs with a broken top. Large ones have thick roots.
    /// </summary>
    /// <returns>False if there was no suitable ground or no room. Then nothing is placed.</returns>
    private bool TryPlaceStump(ForestWorld world, int x, int z, int size, LogBlocks wood)
    {
        // Larger stumps are higher: 1 block, 1 to 2 blocks, or 2 to 3 blocks.
        int height = size == 1 ? 1 : size - 1 + random.NextInt(2);

        // The ground below and directly around the stump may differ by one block at most.
        int lowestGround = int.MaxValue;
        int highestGround = 0;
        for (int offsetX = -1; offsetX <= size; offsetX++)
        {
            for (int offsetZ = -1; offsetZ <= size; offsetZ++)
            {
                int ground = GetDryGround(world, x + offsetX, z + offsetZ);
                if (ground == ForestWorld.UnknownHeight)
                {
                    return false;
                }

                lowestGround = Math.Min(lowestGround, ground);
                highestGround = Math.Max(highestGround, ground);
            }
        }

        if (highestGround - lowestGround > 1)
        {
            return false;
        }

        List<BlockPos> positions = new List<BlockPos>();
        for (int offsetX = 0; offsetX < size; offsetX++)
        {
            for (int offsetZ = 0; offsetZ < size; offsetZ++)
            {
                // Some columns are one block lower, so the top looks broken and not sawn off.
                bool isBrokenOff = height > 1 && random.NextFloat() < 0.35f;
                int top = highestGround + (isBrokenOff ? height - 1 : height);
                int ground = world.GetGroundHeight(x + offsetX, z + offsetZ);
                for (int y = ground + 1; y <= top; y++)
                {
                    BlockPos position = new BlockPos(x + offsetX, y, z + offsetZ, 0);
                    if (!world.CanPlaceAt(position))
                    {
                        return false;
                    }

                    positions.Add(position);
                }
            }
        }

        PlaceBlocksWithMoss(world, positions, wood.Upright);
        foreach (BlockPos position in positions)
        {
            world.RemovePlant(position.X, position.Y + 1, position.Z);

            // Remember these logs, so that an axe can cut the whole stump at once.
            TreeFelling.Mark(blockAccessor, position);
        }

        PlaceRootsAround(world, x, z, size, wood);
        return true;
    }

    private void PlaceRootsAround(ForestWorld world, int x, int z, int size, LogBlocks wood)
    {
        bool isLarge = size > 1;
        if (!isLarge && random.NextFloat() >= SmallStumpRootsChance)
        {
            return;
        }

        // Go along all 4 sides of the stump. The roots point away from it.
        foreach (BlockFacing direction in BlockFacing.HORIZONTALS)
        {
            for (int along = 0; along < size; along++)
            {
                // The first column outside of the stump on this side.
                bool isEastOrWest = direction.Axis == EnumAxis.X;
                int offsetX = isEastOrWest ? (direction.Normali.X > 0 ? size : -1) : along;
                int offsetZ = isEastOrWest ? along : (direction.Normali.Z > 0 ? size : -1);
                int rootX = x + offsetX;
                int rootZ = z + offsetZ;

                float choice = random.NextFloat();
                if (!isLarge)
                {
                    if (choice < SmallStumpRootChance)
                    {
                        TryPlaceHalfRoot(world, rootX, rootZ, direction, wood);
                    }

                    continue;
                }

                if (choice < RootLogChance)
                {
                    // A thick root: one lying log, and half a block further out where it goes
                    // into the ground.
                    if (TryPlaceRootLog(world, rootX, rootZ, isEastOrWest ? wood.WestEast : wood.NorthSouth))
                    {
                        TryPlaceHalfRoot(world, rootX + direction.Normali.X, rootZ + direction.Normali.Z, direction, wood);
                    }
                }
                else if (choice < RootLogChance + HalfRootChance)
                {
                    TryPlaceHalfRoot(world, rootX, rootZ, direction, wood);
                }
            }
        }
    }

    private bool TryPlaceRootLog(ForestWorld world, int x, int z, Block logBlock)
    {
        int ground = GetDryGround(world, x, z);
        BlockPos position = new BlockPos(x, ground + 1, z, 0);
        if (ground == ForestWorld.UnknownHeight || !world.CanPlaceAt(position))
        {
            return false;
        }

        FillHalfBlockBelow(x, ground, z);
        PlaceBlocksWithMoss(world, new List<BlockPos> { position }, logBlock);
        TreeFelling.Mark(blockAccessor, position);
        world.RemovePlant(x, ground + 2, z);
        return true;
    }

    /// <summary>
    /// Places a root that is half a block high next to the stump, and a quarter further out.
    /// The base game has no such block, so this one is chiselled out of a log.
    /// A chiselled block needs a block entity, so there are only a few of them per stump.
    /// </summary>
    private void TryPlaceHalfRoot(ForestWorld world, int x, int z, BlockFacing direction, LogBlocks wood)
    {
        int ground = GetDryGround(world, x, z);
        BlockPos position = new BlockPos(x, ground + 1, z, 0);
        if (chiselledBlock == null || ground == ForestWorld.UnknownHeight || !world.CanPlaceAt(position))
        {
            return;
        }

        // Chiselled blocks are made of 16 x 16 x 16 small cubes. These are the limits of the higher
        // part near the stump and of the lower part away from it. A root is 12 cubes wide.
        int nearX1 = 2, nearX2 = 14, nearZ1 = 2, nearZ2 = 14;
        int farX1 = 2, farX2 = 14, farZ1 = 2, farZ2 = 14;
        if (direction == BlockFacing.EAST)
        {
            (nearX1, nearX2, farX1, farX2) = (0, 8, 8, 16);
        }
        else if (direction == BlockFacing.WEST)
        {
            (nearX1, nearX2, farX1, farX2) = (8, 16, 0, 8);
        }
        else if (direction == BlockFacing.SOUTH)
        {
            (nearZ1, nearZ2, farZ1, farZ2) = (0, 8, 8, 16);
        }
        else
        {
            (nearZ1, nearZ2, farZ1, farZ2) = (8, 16, 0, 8);
        }

        FillHalfBlockBelow(x, ground, z);
        List<uint> boxes = new List<uint>
        {
            BlockEntityMicroBlock.ToUint(nearX1, 0, nearZ1, nearX2, 8, nearZ2, 0),
            BlockEntityMicroBlock.ToUint(farX1, 0, farZ1, farX2, 4, farZ2, 0),
        };
        if (TreeRoot.TryPlace(blockAccessor, chiselledBlock, position, new[] { wood.Upright }, boxes))
        {
            world.RemovePlant(x, ground + 2, z);
        }
    }

    // ------------------------------------------------------------------ Dead trunks and rotten wood

    private void TryPlaceDeadTrunk(ForestWorld world, int x, int z, LogBlocks wood)
    {
        int height = 3 + random.NextInt(5);
        int ground = GetDryGround(world, x, z);
        if (ground == ForestWorld.UnknownHeight)
        {
            return;
        }

        List<BlockPos> positions = new List<BlockPos>();
        for (int up = 1; up <= height; up++)
        {
            BlockPos position = new BlockPos(x, ground + up, z, 0);
            if (!world.CanPlaceAt(position))
            {
                return;
            }

            positions.Add(position);
        }

        FillHalfBlockBelow(x, ground, z);
        PlaceBlocksWithMoss(world, positions, wood.Upright);
    }

    /// <summary>
    /// Places the game's own small rotten log: west end, 1 to 3 middle parts, east end.
    /// These blocks break when nothing is below them, so the ground must be exactly flat.
    /// </summary>
    private void TryPlaceRottenLog(ForestWorld world, int x, int z)
    {
        int length = 3 + random.NextInt(3);
        if (rottenLogWest == null || rottenLogMiddle == null || rottenLogEast == null)
        {
            return;
        }

        int ground = GetDryGround(world, x, z);
        if (ground == ForestWorld.UnknownHeight)
        {
            return;
        }

        for (int along = 0; along < length; along++)
        {
            bool isFlat = GetDryGround(world, x + along, z) == ground;
            if (!isFlat || !world.CanPlaceAt(new BlockPos(x + along, ground + 1, z, 0)))
            {
                return;
            }
        }

        for (int along = 0; along < length; along++)
        {
            Block part = rottenLogMiddle;
            if (along == 0)
            {
                part = rottenLogWest;
            }
            else if (along == length - 1)
            {
                part = rottenLogEast;
            }

            blockAccessor.SetBlock(part.Id, new BlockPos(x + along, ground + 1, z, 0));
        }
    }

    // ------------------------------------------------------------------ Stones and wood in the water

    private void DressWaters(IMapChunk mapChunk, int startX, int startZ, List<WaterBody> waters, List<string> localWoods)
    {
        List<string>? woods = GetWoodsOrDriftwood(localWoods);
        waterDressing.Dress(mapChunk, startX, startZ, waters, direction =>
        {
            if (woods == null)
            {
                return null;
            }

            LogBlocks wood = ChooseWood(woods);
            return direction == BlockFacing.UP ? wood.Upright : direction == BlockFacing.EAST ? wood.WestEast : wood.NorthSouth;
        });
    }

    // ------------------------------------------------------------------ Logs across rivers and ravines

    /// <summary>Places at most one log bridge: across a ravine, or otherwise across a river.</summary>
    private void PlaceBridge(ForestWorld world, int startX, int startZ, List<WaterBody> waters, List<string> localWoods)
    {
        List<string>? woods = GetWoodsOrDriftwood(localWoods);
        if (woods == null)
        {
            return;
        }

        // Ravines come first. Many have a river at the bottom, and a log high above it looks better.
        // Forests are often thin on rocky ground, so their density does not matter here.
        bool searchesRavine = random.NextFloat() < RavineSearchChance && config.LogsAcrossRavines;
        if (searchesRavine)
        {
            List<GapStart> ravineStarts = FindRavineStarts(world, startX, startZ);
            if (TryPlaceOneBridge(world, startX, startZ, ravineStarts, RavineSearchAttempts, ravineBridges, DistanceBetweenRavineBridges, isRavine: true, ChooseWood(woods)))
            {
                return;
            }
        }

        List<GapStart> riverStarts = new List<GapStart>();
        List<GapStart> stillWaterStarts = new List<GapStart>();
        foreach (WaterBody water in waters)
        {
            bool isRiver = water.Kind == WaterKind.River;
            double amount = isRiver ? config.LogAcrossRiverAmount : config.LogAcrossStillWaterAmount;
            if (config.LogsAcrossRivers && water.GetsLogAcross(serverApi.WorldManager.Seed, startX, startZ, amount))
            {
                AddWaterStarts(isRiver ? riverStarts : stillWaterStarts, water, startX, startZ);
            }
        }

        // Each has its own memory. Otherwise a log across a pond would keep the logs away from all rivers around it.
        if (!TryPlaceOneBridge(world, startX, startZ, riverStarts, WaterSearchAttempts, riverBridges, DistanceBetweenRiverBridges, isRavine: false, ChooseWood(woods)))
        {
            TryPlaceOneBridge(world, startX, startZ, stillWaterStarts, WaterSearchAttempts, stillWaterBridges, DistanceBetweenStillWaterBridges, isRavine: false, ChooseWood(woods));
        }
    }

    /// <summary>The trees of this chunk, or grey driftwood if there are none. Null if that is missing too.</summary>
    private List<string>? GetWoodsOrDriftwood(List<string> localWoods)
    {
        if (localWoods.Count > 0)
        {
            return localWoods;
        }

        return logBlocksByWood.ContainsKey("aged") ? new List<string> { "aged" } : null;
    }

    /// <summary>A column down in a river or ravine, and the direction in which a log could cross it.</summary>
    private readonly record struct GapStart(int X, int Z, bool AlongX);

    /// <summary>Tries some random start columns until one log bridge fits.</summary>
    /// <returns>True if a bridge was placed.</returns>
    private bool TryPlaceOneBridge(ForestWorld world, int startX, int startZ, List<GapStart> starts, int attempts, BridgeMemory knownBridges, int neededDistance, bool isRavine, LogBlocks wood)
    {
        int chosenThickness = random.NextFloat() < ThickBridgeChance ? 2 : 1;
        int otherThickness = chosenThickness == 2 ? 1 : 2;
        for (int attempt = 0; attempt < attempts && starts.Count > 0; attempt++)
        {
            // Take each start only once, so that no attempt is wasted.
            int startIndex = random.NextInt(starts.Count);
            GapStart start = starts[startIndex];
            starts.RemoveAt(startIndex);
            if (knownBridges.HasBridgeNear(start.X, start.Z, neededDistance))
            {
                continue;
            }

            // If there is no place for a log of the chosen thickness, the other one is fine too.
            // Wide ravines always get a thick log, because SpanSearch allows no thin one that long.
            bool wasPlaced = TryPlaceSpan(world, startX, startZ, start, isRavine, chosenThickness, wood)
                || TryPlaceSpan(world, startX, startZ, start, isRavine, otherThickness, wood);
            if (wasPlaced)
            {
                knownBridges.Remember(start.X, start.Z);
                Mod.Logger.Debug("Log across at ={0} {1} ={2}", start.X, world.GetGroundHeight(start.X, start.Z) + 5, start.Z);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Finds columns with much higher ground on two opposite sides. This only reads the height map
    /// of the game, which is fast, so that chunks without a ravine cost almost no time.
    /// </summary>
    private static List<GapStart> FindRavineStarts(ForestWorld world, int startX, int startZ)
    {
        List<GapStart> ravineStarts = new List<GapStart>();
        for (int x = startX; x < startX + ForestWorld.ChunkSize; x += GapSearchStep)
        {
            for (int z = startZ; z < startZ + ForestWorld.ChunkSize; z += GapSearchStep)
            {
                int floor = world.GetMapHeight(x, z);
                if (floor == ForestWorld.UnknownHeight)
                {
                    continue;
                }

                foreach (bool alongX in new[] { true, false })
                {
                    int neededRim = floor + SmallestRavineDepth;
                    bool isRavine = HasHighGround(world, x, z, alongX, -1, neededRim)
                        && HasHighGround(world, x, z, alongX, 1, neededRim);
                    if (isRavine)
                    {
                        ravineStarts.Add(new GapStart(x, z, alongX));
                    }
                }
            }
        }

        return ravineStarts;
    }

    /// <summary>True if the ground reaches this height somewhere on one side of a column.</summary>
    private static bool HasHighGround(ForestWorld world, int x, int z, bool alongX, int direction, int neededHeight)
    {
        for (int distance = GapSearchStep; distance <= WidestRavineSide; distance += GapSearchStep)
        {
            (int columnX, int columnZ) = Step(x, z, alongX, distance * direction, 0);
            if (world.GetMapHeight(columnX, columnZ) >= neededHeight)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasWaterOnGround(ForestWorld world, int x, int z)
    {
        // Wood and stones that a neighbour chunk has already placed can count as ground. The water around them is
        // still there. So look for it a little lower too, or a pond would change its outline and get a second try.
        const int highestWood = 8;
        const int highestStone = 3;
        int ground = world.GetGroundHeight(x, z);
        if (ground == ForestWorld.UnknownHeight)
        {
            return false;
        }

        int stones = 0;
        BlockPos position = new BlockPos(x, ground + 1, z, 0);
        for (int depth = 0; depth < highestWood && position.Y > 1; depth++)
        {
            if (world.HasFluid(x, position.Y, z))
            {
                return true;
            }

            Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
            stones += ForestWorld.IsGroundMaterial(block) ? 1 : 0;
            if (stones > highestStone || ForestWorld.IsPlainSoil(block))
            {
                return false;
            }

            position.Y--;
        }

        return false;
    }

    private static void AddWaterStarts(List<GapStart> starts, WaterBody water, int startX, int startZ)
    {
        for (int x = startX; x < startX + ForestWorld.ChunkSize; x += GapSearchStep)
        {
            for (int z = startZ; z < startZ + ForestWorld.ChunkSize; z += GapSearchStep)
            {
                if (water.Columns.Contains((x, z)))
                {
                    starts.Add(new GapStart(x, z, AlongX: true));
                    starts.Add(new GapStart(x, z, AlongX: false));
                }
            }
        }
    }

    private bool TryPlaceSpan(ForestWorld world, int startX, int startZ, GapStart start, bool isRavine, int thickness, LogBlocks wood)
    {
        (int x, int z, bool alongX) = start;

        // The search asks for the same steps again and again, so remember the answers.
        Dictionary<int, SpanColumn?> knownSteps = new Dictionary<int, SpanColumn?>();
        SpanColumn? GetStep(int offset)
        {
            if (!knownSteps.TryGetValue(offset, out SpanColumn? step))
            {
                // Only the 8 chunks around this one are ready to be changed. Never look further.
                int positionInChunk = alongX ? x + offset - startX : z + offset - startZ;
                bool isInReach = positionInChunk >= -ForestWorld.ChunkSize && positionInChunk < 2 * ForestWorld.ChunkSize;
                step = isInReach ? GetSpanColumn(world, x, z, alongX, offset, thickness) : null;
                knownSteps[offset] = step;
            }

            return step;
        }

        Span? foundSpan = isRavine
            ? SpanSearch.FindAcrossRavine(GetStep, thickness)
            : SpanSearch.FindAcrossRiver(GetStep, thickness);
        if (foundSpan == null)
        {
            return false;
        }

        Span span = foundSpan.Value;
        int length = span.LastOffset - span.FirstOffset + 1;
        bool mayCrossRiver = config.LogsAcrossRivers
            && WaterBody.MayCrossRiver(serverApi.WorldManager.Seed, startX, startZ, config.LogAcrossRiverAmount);
        if (isRavine && !mayCrossRiver)
        {
            // A ravine with a river counts as a river.
            for (int offset = span.FirstOffset; offset <= span.LastOffset; offset++)
            {
                if (GetStep(offset) is { HasWater: true })
                {
                    return false;
                }
            }
        }

        (int logX, int logZ) = Step(x, z, alongX, span.FirstOffset, 0);
        if (!FitsBesidePeople(world, startX, startZ, logX, logZ, alongX, length))
        {
            return false;
        }

        bool wasPlaced = TryPlaceLogBlocks(world, logX, span.LogBottom, logZ, alongX, length, thickness, wood, allowRock: isRavine);
        if (wasPlaced)
        {
            // The tree stood on one of the two banks. Without a good spot there is just no stump.
            PlaceStumpNearLog(world, startX, startZ, logX, logZ, alongX, length, thickness, wood);
        }

        return wasPlaced;
    }

    /// <summary>
    /// Logs across water and ravines keep away from the bridges that people built, and are rarer in
    /// cities. Many ravines have a river at the bottom, so this is the same for both.
    /// </summary>
    private bool FitsBesidePeople(ForestWorld world, int startX, int startZ, int logX, int logZ, bool alongX, int length)
    {
        // One number per chunk, or the many attempts in a chunk would find a way around the rule.
        int randomNumber = MonolithSites.GetRandomNumber(serverApi.WorldManager.Seed, startX, startZ, LogBridgeQuestion);
        (int middleX, int middleZ) = Step(logX, logZ, alongX, length / 2, 0);
        if (!HumanTraces.KeepsLogBridge(world.Humans.GetLandUse(middleX, middleZ), randomNumber))
        {
            return false;
        }

        for (int offset = 0; offset < length; offset++)
        {
            (int x, int z) = Step(logX, logZ, alongX, offset, 0);
            if (world.Humans.IsNearBridge(x, z))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Describes one step along the log for the span search: the ground and water below the full
    /// thickness of the log, and the ground beside it. Null means: do not build here.
    /// </summary>
    private static SpanColumn? GetSpanColumn(ForestWorld world, int x, int z, bool alongX, int offset, int thickness)
    {
        int lowestGround = int.MaxValue;
        int highestGround = 0;
        int lowestSideGround = int.MaxValue;
        int waterSurface = -1;
        for (int across = -GroundMargin; across < thickness + GroundMargin; across++)
        {
            (int columnX, int columnZ) = Step(x, z, alongX, offset, across);
            int ground = world.GetGroundHeight(columnX, columnZ);
            if (ground == ForestWorld.UnknownHeight || !world.IsFreeOfStructures(columnX, ground + 1, columnZ))
            {
                return null;
            }

            bool hasWater = world.HasFluid(columnX, ground + 1, columnZ);
            bool isBelowLog = across >= 0 && across < thickness;
            if (!isBelowLog)
            {
                // A cave opening beside the log is as bad as a ledge. 0 means: very deep.
                bool isFirm = hasWater || world.HasSolidGround(columnX, ground, columnZ);
                lowestSideGround = Math.Min(lowestSideGround, isFirm ? ground : 0);
                continue;
            }

            // A cave below the log can't carry it, but the log may cross it. 0 means: very deep.
            bool carriesLog = hasWater || world.HasSolidGround(columnX, ground, columnZ);
            lowestGround = Math.Min(lowestGround, carriesLog ? ground : 0);
            highestGround = Math.Max(highestGround, ground);
            if (hasWater)
            {
                // Follow the water up to its surface.
                int surface = ground + 1;
                while (world.HasFluid(columnX, surface + 1, columnZ))
                {
                    surface++;
                }

                waterSurface = Math.Max(waterSurface, surface);
            }
        }

        return new SpanColumn(lowestGround, highestGround, lowestSideGround, waterSurface);
    }
}
