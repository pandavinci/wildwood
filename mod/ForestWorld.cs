using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;

namespace Wildwood;

/// <summary>
/// Answers questions about the world while it is being generated: how high is the ground,
/// how dense is the forest, is there a house here, may I put a block here?
/// Each mod system makes its own copy, because generation steps can run on different threads.
/// </summary>
public class ForestWorld
{
    // The game stores the world in columns of 32 x 32 blocks, called chunks.
    public const int ChunkSize = 32;

    // Returned by GetGroundHeight where the ground is unknown or nothing may be built.
    public const int UnknownHeight = -1;

    // Keep this many blocks free below the top of the world.
    private const int DistanceToWorldTop = 40;

    // Climate limits for the old, mossy forest look.
    // Temperature is the yearly average in degrees Celsius. Rainfall goes from 0 to 1.
    private const float ColdestTemperature = -8f;
    private const float WarmestTemperature = 17f;
    private const float LowestRainfall = 0.3f;

    // Rocks may also lie in plains and in warm forests (bamboo), but not in deserts or on ice sheets.
    private const float ColdestTemperatureForRocks = -15f;
    private const float LowestRainfallForRocks = 0.25f;

    // The forest map goes from 0 (no trees) to 1 (dense). Below the first value nothing is placed,
    // above the second value the full amount.
    private const float ForestStartsAt = 0.12f;
    private const float ForestIsFullAt = 0.45f;

    // Groves are special spots, roughly this many blocks apart, with more moss, ferns and props.
    private const double GroveSpacing = 180.0;

    // The grove noise goes from 0 to 1. Only its peaks above this value become groves.
    // Measured: 0.76 makes about 15% of the area a grove, 0.66 would make it 29%.
    private const double GroveThreshold = 0.76;

    // Free space to keep around houses and ruins.
    private const int DistanceToStructures = 3;

    // The fields of the mod Forgotten Cities start with this in the game's list of structures.
    private const string FieldCode = "forgottencities:field";

    // Wildwood's mark for stones out of which the game may make no spring. It keeps nothing else away.
    private const string NoSpringsCode = "wildwood:nosprings";

    // The game's height map can be older than Wildwood's own bumps and rocks. From the height it gives,
    // the search climbs at most this many blocks to find the real surface.
    private const int HighestClimb = 24;

    // How many blocks below the surface must be solid, so that nothing is built above a cave.
    private const int NeededSolidDepth = 3;

    private readonly ICoreServerAPI serverApi;
    private readonly IWorldGenBlockAccessor blockAccessor;
    private readonly ModSystemWorldGenStructures? storyStructures;
    private readonly NormalizedSimplexNoise groveNoise;
    private readonly float globalForestation;
    private readonly List<(Cuboidi Area, bool IsField)> nearbyStructures = new List<(Cuboidi, bool)>();

    // Half blocks of the Terrain Slabs mod for each full block, or null where there is none.
    private readonly Dictionary<int, Block?> slabByFullBlock = new Dictionary<int, Block?>();

    // Moss blocks. They are "decor": a thin layer on one face of another block.
    private readonly Block? topMossFull;
    private readonly Block? topMossPatchy;
    private readonly Block? sideMoss;

    /// <summary>
    /// True if the mod Moss On Slabs is installed. It draws moss at the right height on half blocks.
    /// Without it, the moss would float half a block above them.
    /// </summary>
    public bool CanPutMossOnHalfBlocks { get; }

    /// <summary>The cities, fields and bridges of other mods. All generation steps share it.</summary>
    public HumanTraces Humans { get; }

    public ForestWorld(ICoreServerAPI serverApi, IWorldGenBlockAccessor blockAccessor)
    {
        this.serverApi = serverApi;
        this.blockAccessor = blockAccessor;
        storyStructures = serverApi.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
        CanPutMossOnHalfBlocks = serverApi.ModLoader.IsModEnabled("mossonslabs");
        Humans = ObjectCacheUtil.GetOrCreate(serverApi, "wildwood-humantraces", () => new HumanTraces(
            key => serverApi.ObjectCache.TryGetValue(key, out object? found) ? found : null,
            (message, error) =>
            {
                serverApi.Logger.Warning("[wildwood] {0} The error was: {1}", message, error);
            }));

        // The world setting "globalForestation" makes the whole world more or less wooded.
        // The base game adds it to the forest map, so do the same.
        ITreeAttribute worldSettings = serverApi.WorldManager.SaveGame.WorldConfiguration;
        globalForestation = worldSettings.GetString("globalForestation").ToFloat();

        // The noise gives a smooth random value for every position. Same seed, same values.
        groveNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / GroveSpacing, 0.5, serverApi.WorldManager.Seed + 51001);

        topMossFull = FindBlock("mosslayertinted-full");
        topMossPatchy = FindBlock("mosslayertinted-patchy");
        sideMoss = FindBlock("attachingplant-spottymoss");
    }

    // ------------------------------------------------------------------ Looking up blocks

    /// <summary>Looks up a block. A missing one gives a single warning and null, never a crash.</summary>
    public Block? FindBlock(string code)
    {
        Block? block = serverApi.World.GetBlock(new AssetLocation(code));
        if (block == null)
        {
            serverApi.Logger.Warning("[wildwood] Block '{0}' does not exist. Props that need it are skipped.", code);
        }

        return block;
    }

    /// <summary>
    /// Finds the half block that belongs to a full block, for example half granite for granite.
    /// These come from the mod Terrain Slabs. Returns null if that mod is not installed.
    /// </summary>
    public Block? FindHalfBlock(Block fullBlock)
    {
        if (slabByFullBlock.TryGetValue(fullBlock.Id, out Block? knownSlab))
        {
            return knownSlab;
        }

        // Terrain Slabs puts the home of the full block after the first word of the name:
        // "game:soil-medium-normal" becomes "terrainslabs:soil-game-medium-normal".
        string firstWord = fullBlock.FirstCodePart();
        string otherWords = fullBlock.Code.Path.Substring(firstWord.Length);
        string slabPath = firstWord + "-" + fullBlock.Code.Domain + otherWords;
        Block? slab = serverApi.World.GetBlock(new AssetLocation("terrainslabs", slabPath));
        slabByFullBlock[fullBlock.Id] = slab;
        return slab;
    }

    // ------------------------------------------------------------------ Houses and ruins

    /// <summary>Remembers all houses, ruins and so on near a chunk. Call this once per chunk.</summary>
    /// <param name="margin">How many blocks around the chunk are included too.</param>
    /// <param name="ignoreGiants">True for the steps that build or decorate the colossal monoliths
    /// and giant stumps. For all other steps, their clearing counts as a structure.</param>
    public void LoadNearbyStructures(int chunkX, int chunkZ, int margin, bool ignoreGiants = false)
    {
        nearbyStructures.Clear();
        int startX = chunkX * ChunkSize;
        int startZ = chunkZ * ChunkSize;
        BlockPos from = new BlockPos(startX - margin, 0, startZ - margin, 0);
        BlockPos to = new BlockPos(startX + ChunkSize + margin, blockAccessor.MapSizeY, startZ + ChunkSize + margin, 0);
        serverApi.World.BlockAccessor.WalkStructures(from, to, structure =>
        {
            if (!IsBuilding(structure) && (ignoreGiants || !GiantKind.IsStructure(structure.Code)))
            {
                return;
            }

            Cuboidi area = structure.Location.Clone();
            area.GrowBy(DistanceToStructures, DistanceToStructures, DistanceToStructures);
            nearbyStructures.Add((area, structure.Code?.StartsWith(FieldCode, System.StringComparison.Ordinal) == true));
        });
    }

    /// <summary>False for the areas of Wildwood's own giant things, and for the marks around its stones.</summary>
    public static bool IsBuilding(GeneratedStructure structure)
    {
        return structure.Code != NoSpringsCode && !GiantKind.IsStructure(structure.Code);
    }

    /// <summary>
    /// Keeps the springs of the game out of Wildwood's stones. At the end of the vegetation step, GenRivulets replaces
    /// stone blocks that have air on one side by water. It takes a large stone for a cliff.
    /// </summary>
    public static void KeepSpringsAway(IMapChunk mapChunk, BlockPos middle, int radius, int height)
    {
        mapChunk.MapRegion.AddGeneratedStructure(new GeneratedStructure
        {
            Code = NoSpringsCode,
            Group = NoSpringsCode,
            Location = new Cuboidi(middle.X - radius, middle.Y, middle.Z - radius, middle.X + radius, middle.Y + height, middle.Z + radius),
            SuppressRivulets = true,
        });
    }

    /// <summary>True if no house, ruin or story place is at this position.</summary>
    /// <param name="ignoreFields">True if the fields of Forgotten Cities don't count as structures.</param>
    public bool IsFreeOfStructures(int x, int y, int z, bool ignoreFields = false)
    {
        foreach ((Cuboidi area, bool isField) in nearbyStructures)
        {
            if (isField && ignoreFields)
            {
                continue;
            }

            bool insideX = x >= area.X1 && x <= area.X2;
            bool insideY = y >= area.Y1 && y <= area.Y2;
            bool insideZ = z >= area.Z1 && z <= area.Z2;
            if (insideX && insideY && insideZ)
            {
                return false;
            }
        }

        // Story places also keep trees away, so ask with the "trees" category.
        IStructureLocation? storyPlace = storyStructures?.GetIntersectingStructure(x, z, ModStdWorldGen.TreesHashCode);
        return storyPlace == null;
    }

    // ------------------------------------------------------------------ Ground

    /// <summary>
    /// The height from the game's own height map, or UnknownHeight. This map can be older than
    /// Wildwood's bumps and rocks. Most callers want GetGroundHeight instead.
    /// </summary>
    public int GetMapHeight(int x, int z)
    {
        bool insideWorld = x >= 0 && z >= 0 && x < blockAccessor.MapSizeX && z < blockAccessor.MapSizeZ;
        if (!insideWorld)
        {
            return UnknownHeight;
        }

        IMapChunk? mapChunk = blockAccessor.GetMapChunk(x / ChunkSize, z / ChunkSize);
        if (mapChunk == null)
        {
            return UnknownHeight;
        }

        int indexInChunk = (z % ChunkSize) * ChunkSize + (x % ChunkSize);
        int height = mapChunk.WorldGenTerrainHeightMap[indexInChunk];
        bool isUsable = height >= 1 && height <= blockAccessor.MapSizeY - DistanceToWorldTop;
        return isUsable ? height : UnknownHeight;
    }

    /// <summary>Height of the highest ground block, ignoring trees and plants. Half blocks count too.</summary>
    public int GetGroundHeight(int x, int z)
    {
        int height = GetMapHeight(x, z);
        if (height == UnknownHeight)
        {
            return UnknownHeight;
        }

        // Half blocks and freshly placed bumps and rocks are not in the height map.
        // So go up as long as there is more ground directly above.
        BlockPos position = new BlockPos(x, height, z, 0);
        for (int climb = 0; climb < HighestClimb; climb++)
        {
            position.Y = height + 1;
            Block blockAbove = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
            bool isMoreGround = blockAbove.Replaceable < 6000 && IsGroundMaterial(blockAbove);
            if (!isMoreGround)
            {
                break;
            }

            height++;
        }

        return height;
    }

    /// <summary>
    /// True if the surface block and the blocks below it really exist. The height map does not
    /// know about every cave opening, so this looks at the blocks themselves.
    /// </summary>
    public bool HasSolidGround(int x, int ground, int z)
    {
        for (int depth = 0; depth <= NeededSolidDepth; depth++)
        {
            Block block = blockAccessor.GetBlock(new BlockPos(x, ground - depth, z, 0), BlockLayersAccess.Solid);
            if (block.Id == 0 || !IsGroundMaterial(block))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True if the block has a solid top at full height. Don't ask SideSolid alone for this:
    /// the mod Place On Slabs sets it to "solid" for the top of every half block as well.
    /// </summary>
    public static bool HasFullTop(Block block)
    {
        bool isHalfBlock = block.Code?.Domain == "terrainslabs";
        if (isHalfBlock || !block.SideSolid[BlockFacing.UP.Index] || block.CollisionBoxes == null)
        {
            return false;
        }

        // The collision boxes are the real shape. Here 1 is the height of a full block.
        foreach (Cuboidf box in block.CollisionBoxes)
        {
            if (box.Y2 >= 0.99f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True if moss can lie on top of this block without floating above it.</summary>
    public bool CanCarryMossOnTop(Block block)
    {
        bool isHalfBlock = block.Code?.Domain == "terrainslabs";
        return HasFullTop(block) || (isHalfBlock && CanPutMossOnHalfBlocks);
    }

    public static bool IsGroundMaterial(Block block)
    {
        return block.BlockMaterial == EnumBlockMaterial.Soil
            || block.BlockMaterial == EnumBlockMaterial.Gravel
            || block.BlockMaterial == EnumBlockMaterial.Sand
            || block.BlockMaterial == EnumBlockMaterial.Stone;
    }

    /// <summary>True for the natural soil of the game, with or without grass, for example "soil-medium-normal".</summary>
    public static bool IsPlainSoil(Block block)
    {
        return block.Code?.Domain == "game" && block.FirstCodePart() == "soil" && block.EntityClass == null;
    }

    /// <summary>True if there is water, lava or lake ice at this position.</summary>
    public bool HasFluid(int x, int y, int z)
    {
        Block fluid = blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Fluid);
        return fluid.Id != 0;
    }

    /// <summary>
    /// Ground and water of a column. Null where nothing may be built into the water: flowing or salt water,
    /// ice, buildings, cities and loose ground above caves.
    /// </summary>
    public WaterColumn? GetWaterColumn(int x, int z)
    {
        int ground = GetGroundHeight(x, z);
        if (ground == UnknownHeight
            || !HasSolidGround(x, ground, z)
            || !IsFreeOfStructures(x, ground + 1, z)
            || Humans.GetLandUse(x, z) != HumanTraces.Wilderness
            || Humans.IsNearBridge(x, z))
        {
            return null;
        }

        int surface = ground;
        while (HasFluid(x, surface + 1, z))
        {
            surface++;
        }

        if (surface == ground)
        {
            return new WaterColumn(ground, -1);
        }

        return IsStillWater(x, surface, z) ? new WaterColumn(ground, surface) : null;
    }

    /// <summary>True for fresh water that does not flow.</summary>
    public bool IsStillWater(int x, int y, int z)
    {
        Block fluid = blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Fluid);
        return fluid.LiquidCode == "water" && fluid.Code.Path.StartsWith("water-still", System.StringComparison.Ordinal);
    }

    /// <summary>Digs one column out or fills it up, so that its ground has the wanted height.</summary>
    /// <param name="soil">Fills the column below its surface.</param>
    /// <param name="freeHeight">So many blocks above the ground are cleared. Only plants and rocks can be there.</param>
    public void SetGround(Block soil, Block surface, int x, int z, int height, int freeHeight)
    {
        int natural = GetGroundHeight(x, z);

        // Start one block lower, because the natural surface may be a half block.
        for (int y = System.Math.Min(natural, height); y < height; y++)
        {
            blockAccessor.SetBlock(soil.Id, new BlockPos(x, y, z, 0));
        }

        blockAccessor.SetBlock(surface.Id, new BlockPos(x, height, z, 0));
        for (int y = System.Math.Max(natural + 1, height + freeHeight); y > height; y--)
        {
            blockAccessor.SetBlock(0, new BlockPos(x, y, z, 0));
        }

        // The game does not change this map any more in this pass. Wildwood's next steps read it.
        IMapChunk? mapChunk = blockAccessor.GetMapChunk(x / ChunkSize, z / ChunkSize);
        if (mapChunk != null)
        {
            mapChunk.WorldGenTerrainHeightMap[z % ChunkSize * ChunkSize + x % ChunkSize] = (ushort)height;
        }
    }

    // ------------------------------------------------------------------ Climate and forest

    /// <summary>Yearly average temperature in degrees Celsius, and rainfall from 0 to 1.</summary>
    public (float Temperature, float Rainfall) GetClimate(IMapChunk mapChunk, int x, int y, int z)
    {
        // The climate number packs three values: temperature, rainfall and geologic activity.
        int regionSize = serverApi.WorldManager.RegionSize;
        int climate = mapChunk.MapRegion.ClimateMap.GetUnpaddedIntLerpedForBlockPos(x, z, regionSize);
        int packedTemperature = (climate >> 16) & 0xFF;
        int packedRainfall = (climate >> 8) & 0xFF;
        int heightAboveSea = y - serverApi.World.SeaLevel;
        float temperature = Climate.GetScaledAdjustedTemperatureFloat(packedTemperature, heightAboveSea);
        float rainfall = Climate.GetRainFall(packedRainfall, y) / 255f;
        return (temperature, rainfall);
    }

    /// <summary>True if moss carpets, stumps and so on suit this climate.</summary>
    public static bool IsForestClimate(float temperature, float rainfall)
    {
        return temperature >= ColdestTemperature
            && temperature <= WarmestTemperature
            && rainfall >= LowestRainfall;
    }

    /// <summary>How many trees grow here, from 0 (none) to 1 (dense), in any climate.</summary>
    private float GetTreeCover(IMapChunk mapChunk, int x, int z)
    {
        // The forest map stores one plain number per point, so it needs the plain interpolation.
        int regionSize = serverApi.WorldManager.RegionSize;
        IntDataMap2D forestMap = mapChunk.MapRegion.ForestMap;
        float mapX = (float)(x % regionSize) / regionSize * forestMap.InnerSize;
        float mapZ = (float)(z % regionSize) / regionSize * forestMap.InnerSize;
        float forest = forestMap.GetUnpaddedIntLerped(mapX, mapZ) / 255f + globalForestation;
        float density = (forest - ForestStartsAt) / (ForestIsFullAt - ForestStartsAt);
        return GameMath.Clamp(density, 0f, 1f);
    }

    /// <summary>Forest density from 0 to 1. It is 0 where the climate does not fit.</summary>
    public float GetForestDensity(IMapChunk mapChunk, int x, int y, int z)
    {
        (float temperature, float rainfall) = GetClimate(mapChunk, x, y, z);
        return IsForestClimate(temperature, rainfall) ? GetTreeCover(mapChunk, x, z) : 0f;
    }

    /// <summary>True if the maps of the game show the sea here. It never looks at the real ground.</summary>
    public bool IsOcean(IMapChunk mapChunk, int x, int z)
    {
        IntDataMap2D? oceanMap = mapChunk.MapRegion.OceanMap;
        if (oceanMap?.Data == null || oceanMap.Data.Length == 0)
        {
            return false;
        }

        int regionSize = serverApi.WorldManager.RegionSize;
        float mapX = (float)(x % regionSize) / regionSize * oceanMap.InnerSize;
        float mapZ = (float)(z % regionSize) / regionSize * oceanMap.InnerSize;
        return oceanMap.GetUnpaddedIntLerped(mapX, mapZ) > 0;
    }

    /// <summary>
    /// How many rocks fit here, from 0 to 1. This is 1 in a dense cool forest, a little lower in
    /// warm forests, small but not 0 in plains, and 0 in deserts.
    /// </summary>
    public float GetRockDensity(IMapChunk mapChunk, int x, int y, int z)
    {
        (float temperature, float rainfall) = GetClimate(mapChunk, x, y, z);
        if (temperature < ColdestTemperatureForRocks || rainfall < LowestRainfallForRocks)
        {
            return 0f;
        }

        const float amountInPlains = 0.25f;
        float amountInForest = temperature <= WarmestTemperature ? 1f : 0.6f;
        float treeCover = GetTreeCover(mapChunk, x, z);
        return amountInPlains + (amountInForest - amountInPlains) * treeCover;
    }

    /// <summary>How much this position belongs to a grove, from 0 (not at all) to 1 (its middle).</summary>
    public float GetGroveStrength(int x, int z)
    {
        double noise = groveNoise.Noise(x, z);
        double strength = (noise - GroveThreshold) / 0.12;
        return (float)GameMath.Clamp(strength, 0.0, 1.0);
    }

    // ------------------------------------------------------------------ Changing blocks

    /// <summary>True if only air, plants or leaves are here, and no water.</summary>
    public bool CanPlaceAt(BlockPos position)
    {
        Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
        if (fluid.Id != 0)
        {
            return false;
        }

        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        if (block.Id == 0)
        {
            return true;
        }

        // Blocks with an entity (berry bushes, chests) hold extra data. Leave them alone.
        if (block.EntityClass != null)
        {
            return false;
        }

        bool isPlantOrLeaves = block.BlockMaterial == EnumBlockMaterial.Plant || block.BlockMaterial == EnumBlockMaterial.Leaves;
        return isPlantOrLeaves || block.Replaceable >= 6000;
    }

    /// <summary>True if this is loose ground (soil, sand, gravel), so that something can sink into it.</summary>
    /// <param name="allowRock">True: plain rock is fine too. Ore never is.</param>
    public bool CanDigAt(BlockPos position, bool allowRock = false)
    {
        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        bool isLoose = block.BlockMaterial == EnumBlockMaterial.Soil
            || block.BlockMaterial == EnumBlockMaterial.Gravel
            || block.BlockMaterial == EnumBlockMaterial.Sand;
        bool isRock = block.BlockMaterial == EnumBlockMaterial.Stone && block.FirstCodePart() is "rock" or "crackedrock";
        return (isLoose || (allowRock && isRock)) &&block.EntityClass == null && !HasFluid(position.X, position.Y, position.Z);
    }

    /// <summary>
    /// Removes a plant at this position. Needed above new blocks: there may be the upper half
    /// of a tall plant whose lower half was replaced.
    /// </summary>
    public void RemovePlant(int x, int y, int z)
    {
        BlockPos position = new BlockPos(x, y, z, 0);
        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        if (block.BlockMaterial == EnumBlockMaterial.Plant && block.EntityClass == null)
        {
            // Only the plant. Without the layer, the water around a water plant would go too.
            blockAccessor.SetBlock(0, position, BlockLayersAccess.Solid);
        }
    }

    /// <summary>
    /// Removes a plant that touches the bottom of a new block, or it would grow into the block.
    /// This happens where a log reaches over lower ground, for example on a river bank with reeds.
    /// </summary>
    public void RemovePlantBelow(BlockPos position)
    {
        // Two blocks, because the lower half of a tall plant can't stay without its upper half.
        for (int depth = 1; depth <= 2; depth++)
        {
            BlockPos positionBelow = position.DownCopy(depth);
            Block block = blockAccessor.GetBlock(positionBelow, BlockLayersAccess.Solid);
            if (block.BlockMaterial != EnumBlockMaterial.Plant)
            {
                return;
            }

            RemovePlant(positionBelow.X, positionBelow.Y, positionBelow.Z);
        }
    }

    /// <summary>
    /// Puts moss on the top face and the side faces of a block, where they are open.
    /// The game draws moss at the height of a full block. On a half block it would float, so half
    /// blocks only get moss if the mod Moss On Slabs is there to correct the height.
    /// </summary>
    /// <param name="amount">Chance per face, from 0 to 1.</param>
    /// <param name="fullMossChance">Chance that moss on top is a closed cushion instead of patches.</param>
    public void AddMoss(BlockPos position, LCGRandom random, float amount, float fullMossChance = 0.6f)
    {
        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        foreach (BlockFacing face in BlockFacing.ALLFACES)
        {
            if (face == BlockFacing.DOWN)
            {
                continue;
            }

            // Always draw the random number, so the result does not depend on the neighbours.
            bool wantsMoss = random.NextFloat() < amount;
            bool wantsFullMoss = random.NextFloat() < fullMossChance;
            bool canCarryMoss = face == BlockFacing.UP ? CanCarryMossOnTop(block) : block.SideSolid[face.Index];
            if (!wantsMoss || !canCarryMoss)
            {
                continue;
            }

            Block neighbour = blockAccessor.GetBlock(position.AddCopy(face), BlockLayersAccess.Solid);
            if (neighbour.SideSolid[face.Opposite.Index])
            {
                continue;
            }

            Block? moss = sideMoss;
            if (face == BlockFacing.UP)
            {
                moss = wantsFullMoss ? topMossFull : topMossPatchy;
            }

            if (moss != null)
            {
                blockAccessor.SetDecor(moss, position, face);
            }
        }
    }

    /// <summary>
    /// Chooses moss for a chiselled block. Such a block keeps its own list with one moss block for
    /// each of its 6 sides, and draws the moss exactly on its uneven surface.
    /// </summary>
    /// <param name="topAmount">Chance for moss on the surfaces that point up.</param>
    /// <param name="sideAmount">Chance for moss on each of the 4 other sides.</param>
    /// <returns>The block id of the moss for each side, or 0 for no moss.</returns>
    public int[] ChooseMossForChiselledBlock(LCGRandom random, float topAmount, float sideAmount)
    {
        int[] mossBySide = new int[BlockFacing.ALLFACES.Length];
        foreach (BlockFacing face in BlockFacing.ALLFACES)
        {
            bool isTop = face == BlockFacing.UP;
            float amount = isTop ? topAmount : sideAmount;
            Block? moss = isTop ? topMossFull : topMossPatchy;
            bool wantsMoss = random.NextFloat() < amount;
            if (wantsMoss && moss != null && face != BlockFacing.DOWN)
            {
                mossBySide[face.Index] = moss.Id;
            }
        }

        return mossBySide;
    }

    // ------------------------------------------------------------------ Notes about the trees

    private const string TrunkCountsKey = "wildwood-trunks";

    /// <summary>
    /// Saves with the chunk how many trees of both kinds stand in it. The note stays there, because
    /// the neighbour chunks also read it, and they may be generated much later.
    /// </summary>
    public static void SaveTrunkCounts(IMapChunk mapChunk, TrunkCounts counts)
    {
        int[] numbers = { counts.Conifers, counts.LeafyTrees };
        byte[] bytes = new byte[numbers.Length * sizeof(int)];
        System.Buffer.BlockCopy(numbers, 0, bytes, 0, bytes.Length);
        mapChunk.SetModdata(TrunkCountsKey, bytes);
    }

    /// <summary>Reads the notes of a chunk and its 8 neighbours. Without a note, both counts are 0.</summary>
    public TrunkCounts[,] LoadNearbyTrunkCounts(int chunkX, int chunkZ)
    {
        TrunkCounts[,] nearbyCounts = new TrunkCounts[3, 3];
        for (int offsetX = -1; offsetX <= 1; offsetX++)
        {
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                int neighbourX = chunkX + offsetX;
                int neighbourZ = chunkZ + offsetZ;
                bool isInsideWorld = neighbourX >= 0
                    && neighbourZ >= 0
                    && neighbourX < blockAccessor.MapSizeX / ChunkSize
                    && neighbourZ < blockAccessor.MapSizeZ / ChunkSize;
                IMapChunk? mapChunk = isInsideWorld ? blockAccessor.GetMapChunk(neighbourX, neighbourZ) : null;
                byte[]? bytes = mapChunk?.GetModdata(TrunkCountsKey);
                if (bytes == null || bytes.Length != 2 * sizeof(int))
                {
                    continue;
                }

                int[] numbers = new int[2];
                System.Buffer.BlockCopy(bytes, 0, numbers, 0, bytes.Length);
                nearbyCounts[offsetX + 1, offsetZ + 1] = new TrunkCounts(numbers[0], numbers[1]);
            }
        }

        return nearbyCounts;
    }
}
