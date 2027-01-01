using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Last step, when everything else in the chunk is finished: the moss carpet with its mushrooms,
/// moss on the rocks, and plants and half blocks around the foot of the rocks.
/// It must run after the mod Terrain Slabs. That mod turns full blocks into half blocks, and moss
/// that was placed earlier would then float half a block above them.
/// </summary>
public class ForestFloorModSystem : ModSystem
{
    // ---- Moss carpet ----
    // Average size of one mossy area, in blocks.
    private const double CarpetSpacing = 45.0;

    // The noise goes from 0 to 1, and moss grows where it is above this value. Measured with the
    // same kind of noise: 0.66 covers about 29% of the area, so 0.63 covers roughly a third.
    private const double CarpetThreshold = 0.63;

    // In the middle of a grove the threshold is this much lower, so nearly all of it is mossy.
    private const double GroveCarpetBonus = 0.25;

    // Forests of leafy trees only have small, thin patches. There the threshold is this much higher,
    // the bonus of a grove is smaller, and even the middle of a patch is not closed.
    private const double LeafyForestPenalty = 0.13;
    private const double GroveCarpetBonusInLeafyForest = 0.1;
    private const float CarpetAmountInLeafyForest = 0.4f;

    // Moss needs shade. The game's sunlight is 22 under the open sky and gets weaker below leaves.
    // Measured on the ground of generated conifer forests: 28 of 100 columns have 22, and 25 of 100
    // have 18 or less. Between these two numbers the carpet slowly gets closed.
    private const float SunlightWithoutMoss = 22f;
    private const float SunlightWithFullMoss = 18f;

    // The carpet gets thinner towards its edge. This is the width of the edge, in noise units.
    private const double CarpetEdge = 0.06;

    // Chance per carpet block that a group of mushrooms starts there, and the size of a group.
    private const float MushroomGroupChance = 0.004f;
    private const int SmallestMushroomGroup = 2;
    private const int LargestMushroomGroup = 5;
    private const int MushroomGroupRadius = 2;

    // Most mushrooms of an area are of one kind. An area is this many chunks wide.
    private const int MushroomAreaSize = 3;
    private const float LocalMushroomChance = 0.75f;

    // Chance per ground block in the middle of a grove.
    private const float GroveFernChance = 0.05f;

    // ---- Rocks ----
    // Chance for moss on each open face of a rock, in wet and in dry climates.
    private const float RockMossAmount = 0.75f;
    private const float RockMossAmountWhenDry = 0.3f;
    private const float LowestRainfallForMuchMoss = 0.45f;

    // Chances per column around the foot of a rock.
    private const float FootHalfBlockChance = 0.45f;
    private const float FootFernChance = 0.12f;
    private const float FootFlowerChance = 0.10f;

    // ---- Monoliths ----
    // The ground around a monolith is completely mossy up to the first distance from its middle, and
    // the moss ends at the second one.
    private const double MonolithFullMossDistance = 5.0;
    private const double MonolithMossDistance = 9.0;

    // Chance for moss on each open face of its full rock blocks.
    private const float MonolithMossAmount = 0.85f;

    // A loose ring of mushrooms, with some ferns between them. The distances are in blocks.
    private const int MonolithMushrooms = 11;
    private const float MonolithMushroomGapChance = 0.2f;
    private const float MonolithRingDistance = 5.5f;
    private const int MonolithFerns = 12;

    // ---- Colossal monoliths ----
    // The same for the large clearing around a colossal monolith.
    private const double ColossalFullMossDistance = 14.0;
    private const double ColossalMossDistance = 20.0;
    private const int ColossalMushrooms = 34;
    private const float ColossalRingDistance = 15f;
    private const int ColossalFerns = 60;

    // Moss on the upper edges of its full blocks, where rain and leaves collect.
    private const float ColossalLedgeMossAmount = 0.9f;

    // ---- Giant stumps ----
    // The same for the ground around a giant stump. The game's trees start 16 blocks from its middle.
    private const double StumpFullMossDistance = 12.0;
    private const double StumpMossDistance = 17.0;
    private const int StumpMushrooms = 24;
    private const float StumpRingDistance = 13f;
    private const int StumpFerns = 40;
    private const int PlantsInStump = 9;

    // No other plants grow up to this distance from its middle.
    private const int StumpDistanceWithoutPlants = 9;

    // ---- Magical places ----
    // Plants around a colossal monolith and at a magical pond, and how far from the middle they grow.
    private const int ColossalPlants = 330;
    private const double ColossalPlantsFrom = 8;

    // Not further than the clearing, because chunks outside of it don't know about the stone.
    private const double ColossalPlantsTo = 19;
    private const int PondPlants = 130;
    private const double PondPlantsTo = 11;
    private const int PlantsPerPatch = 6;

    // The moss around a magical pond, as around a monolith.
    private const double PondFullMossDistance = 7.0;
    private const double PondMossDistance = 12.0;

    /// <summary>A plant, and the yearly average temperatures it grows in.</summary>
    private sealed record ClimatePlant(string Code, float ColdestTemperature, float WarmestTemperature);

    // The temperatures are the ones of the base game (worldgen/blockpatches).
    private static readonly ClimatePlant[] MushroomKinds =
    {
        new ClimatePlant("mushroom-flyagaric-normal", -20f, 23f),
        new ClimatePlant("mushroom-kingbolete-normal", -5f, 24f),
        new ClimatePlant("mushroom-chanterelle-normal", -1f, 19f),
        new ClimatePlant("mushroom-witchhat-normal", -15f, 20f),
        new ClimatePlant("mushroom-violetwebcap-normal", -20f, 12f),
        new ClimatePlant("mushroom-blacktrumpet-normal", -4f, 21f),
        new ClimatePlant("mushroom-greencrackedrussula-normal", -18f, 12f),
        new ClimatePlant("mushroom-indigomilkcap-normal", 3f, 30f),
        new ClimatePlant("mushroom-lobster-normal", -20f, 30f),
    };

    private static readonly ClimatePlant[] FlowerKinds =
    {
        new ClimatePlant("flower-bluebell-free", -5f, 15f),
        new ClimatePlant("flower-lilyofthevalley-free", 2f, 13f),
        new ClimatePlant("flower-forgetmenot-free", 7f, 20f),
        new ClimatePlant("flower-ghostpipewhite-free", -12f, 12f),
        new ClimatePlant("flower-cowparsley-free", 2f, 20f),
        new ClimatePlant("flower-catmint-free", 5f, 19f),
    };

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private LCGRandom random = null!;
    private LCGRandom areaRandom = null!;
    private NormalizedSimplexNoise carpetNoise = null!;
    private WildwoodConfig config = null!;
    private bool hasLoggedError;

    // Null if it is turned off in the settings.
    private WaterBanks? waterBanks;

    // The giant stump in or beside the current chunk, or null.
    private GiantNote? giantStump;

    // The middles of the magical ponds in or beside the current chunk.
    private List<(int X, int Z)> magicalPonds = new List<(int X, int Z)>();

    private readonly Dictionary<ClimatePlant, Block> blockByPlant = new Dictionary<ClimatePlant, Block>();
    private readonly List<Block> ferns = new List<Block>();

    // Half a block of grassy soil from Terrain Slabs, or null without that mod.
    private Block? grassyHalfBlock;

    // Plants that suit the climate of the current chunk.
    private readonly List<Block> localMushrooms = new List<Block>();
    private readonly List<Block> localFlowers = new List<Block>();
    private Block? mainMushroom;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    public override double ExecuteOrder()
    {
        return 0.65;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: false));
        api.Event.InitWorldGenerator(Initialize, "standard");
    }

    private void Initialize()
    {
        long seed = serverApi.WorldManager.Seed;
        random = new LCGRandom(seed + 54001);
        areaRandom = new LCGRandom(seed + 54002);
        carpetNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / CarpetSpacing, 0.5, seed + 54003);
        ForestWorld world = new ForestWorld(serverApi, blockAccessor);
        forestWorld = world;

        blockByPlant.Clear();
        LoadPlants(forestWorld, MushroomKinds);
        LoadPlants(forestWorld, FlowerKinds);

        ferns.Clear();
        string[] fernCodes = { "fern-eaglefern", "fern-deerfern", "tallfern" };
        foreach (string fernCode in fernCodes)
        {
            Block? fern = forestWorld.FindBlock(fernCode);
            if (fern != null)
            {
                ferns.Add(fern);
            }
        }

        Block? grassySoil = forestWorld.FindBlock("soil-medium-normal");
        grassyHalfBlock = grassySoil == null ? null : forestWorld.FindHalfBlock(grassySoil);

        waterBanks = config.CreekBanks || config.MagicalPlaces
            ? new WaterBanks(serverApi, blockAccessor, world, (x, z, block) => TryPlacePlant(world, x, z, block), ChooseFlowerAt)
            : null;
        PutOurselvesLast();
    }

    /// <summary>
    /// Adds this step to the very end of the last generation pass. Terrain Slabs adds itself to the
    /// end of this list too, before any world generator is initialized. So at this moment
    /// it is already in the list, and this step comes after it.
    /// </summary>
    private void PutOurselvesLast()
    {
        List<ChunkColumnGenerationDelegate>[] stepsByPass = serverApi.Event.GetRegisteredWorldGenHandlers("standard").OnChunkColumnGen;
        List<ChunkColumnGenerationDelegate> lastPass = stepsByPass[(int)EnumWorldGenPass.PreDone];

        // The game can initialize the generators more than once. Never stay in the list twice.
        lastPass.Remove(OnChunkColumnGeneration);
        lastPass.Add(OnChunkColumnGeneration);
    }

    private void LoadPlants(ForestWorld world, ClimatePlant[] plants)
    {
        foreach (ClimatePlant plant in plants)
        {
            Block? block = world.FindBlock(plant.Code);
            if (block != null)
            {
                blockByPlant[plant] = block;
            }
        }
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        if (forestWorld == null)
        {
            return;
        }

        try
        {
            DecorateChunk(forestWorld, request);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Decorating the forest floor failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void DecorateChunk(ForestWorld world, IChunkColumnGenerateRequest request)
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
            middleHeight = serverApi.World.SeaLevel;
        }

        random.InitPositionSeed(request.ChunkX, request.ChunkZ);
        areaRandom.InitPositionSeed(request.ChunkX / MushroomAreaSize, request.ChunkZ / MushroomAreaSize);
        world.LoadNearbyStructures(request.ChunkX, request.ChunkZ, 0, ignoreGiants: true);
        (float temperature, float rainfall) = world.GetClimate(mapChunk, middleX, middleHeight, middleZ);
        ChooseLocalPlants(temperature);
        giantStump = config.GiantStumps
            ? GiantNote.Find(serverApi, GiantKind.Stump, request.ChunkX, request.ChunkZ)
            : null;

        magicalPonds = FindMagicalPonds(request.ChunkX, request.ChunkZ);

        RockNotes notes = RockNotes.TakeFrom(mapChunk);
        HashSet<int> bareColumns = GetBareColumns(notes, request.ChunkX, request.ChunkZ);
        AddRockMoss(world, notes, bareColumns, startX, startZ, rainfall);
        bool isWetEnough = rainfall >= LowestRainfallForMuchMoss && ForestWorld.IsForestClimate(temperature, rainfall);
        float[]? boulderMoss = isWetEnough ? GetMossAroundBoulders(notes, bareColumns, request.ChunkX, request.ChunkZ) : null;
        TrunkCounts[,] nearbyTrunks = world.LoadNearbyTrunkCounts(request.ChunkX, request.ChunkZ);
        RemoveDenMossOutsideForest(mapChunk, startX, startZ, nearbyTrunks);
        MonolithNote? monolith = MonolithNote.TakeFrom(mapChunk);
        GiantNote? colossal = config.ColossalMonoliths
            ? GiantNote.Find(serverApi, GiantKind.ColossalMonolith, request.ChunkX, request.ChunkZ)
            : null;
        LayCarpet(world, mapChunk, startX, startZ, boulderMoss, nearbyTrunks, monolith, colossal);
        DecorateRockFeet(world, notes, startX, startZ);
        PlaceMushroomsAtBoulders(world, notes, request.ChunkX, request.ChunkZ);
        if (monolith != null)
        {
            DecorateMonolith(world, monolith);
        }

        if (colossal != null)
        {
            if (colossal.ChunkX == request.ChunkX && colossal.ChunkZ == request.ChunkZ)
            {
                AddColossalMoss(world, colossal);
            }

            PlacePlantsAroundGiant(world, colossal, ColossalMushrooms, ColossalFerns, ColossalRingDistance, request.ChunkX, request.ChunkZ);
        }

        // The stump itself already got its moss when it was built.
        if (giantStump != null)
        {
            PlacePlantsAroundGiant(world, giantStump, StumpMushrooms, StumpFerns, StumpRingDistance, request.ChunkX, request.ChunkZ);
            if (giantStump.ChunkX == request.ChunkX && giantStump.ChunkZ == request.ChunkZ)
            {
                PlacePlantsInStump(world, giantStump);
            }
        }

        if (config.CreekBanks)
        {
            waterBanks?.Decorate(mapChunk, startX, startZ);
        }

        if (config.MagicalPlaces)
        {
            if (colossal != null)
            {
                PlaceMagicalPlants(world, mapChunk, colossal.X, colossal.Z, ColossalPlants, ColossalPlantsFrom, ColossalPlantsTo, request.ChunkX, request.ChunkZ);
            }

            foreach ((int x, int z) in magicalPonds)
            {
                PlaceMagicalPlants(world, mapChunk, x, z, PondPlants, 0, PondPlantsTo, request.ChunkX, request.ChunkZ);
            }
        }
    }

    /// <summary>
    /// A den is dug before the trees grow, so only now is it clear if it lies in a forest. Without one, its moss
    /// goes away again. All of a den lies in its own chunk.
    /// </summary>
    private void RemoveDenMossOutsideForest(IMapChunk mapChunk, int startX, int startZ, TrunkCounts[,] nearbyTrunks)
    {
        if (mapChunk.GetModdata<int[]>(DenModSystem.NoteKey) is not { Length: > 4 } note
            || ForestKind.IsForest(nearbyTrunks, note[0] - startX, note[2] - startZ))
        {
            return;
        }

        Cuboidi area = DenModSystem.GetArea(DenKind.All[note[4]], new BlockPos(note[0], note[1], note[2], 0));
        for (int x = area.X1; x <= area.X2; x++)
        {
            for (int y = area.Y1; y <= area.Y2; y++)
            {
                for (int z = area.Z1; z <= area.Z2; z++)
                {
                    if (blockAccessor.GetBlockEntity(new BlockPos(x, y, z, 0)) is BlockEntityMicroBlock { BlockName: DenModSystem.BlockName } dug)
                    {
                        dug.DecorIds = new int[BlockFacing.ALLFACES.Length];
                    }
                }
            }
        }
    }

    /// <summary>
    /// The middles of the magical ponds in this chunk and its 8 neighbours. Their notes were written two passes
    /// ago, so they are there, in whatever order the chunks come.
    /// </summary>
    private List<(int X, int Z)> FindMagicalPonds(int chunkX, int chunkZ)
    {
        List<(int X, int Z)> ponds = new List<(int X, int Z)>();
        for (int number = 0; number < 9 && config.MagicalPlaces; number++)
        {
            int neighbourX = chunkX + number % 3 - 1;
            int neighbourZ = chunkZ + number / 3 - 1;
            bool isInsideWorld = neighbourX >= 0
                && neighbourZ >= 0
                && neighbourX < blockAccessor.MapSizeX / ForestWorld.ChunkSize
                && neighbourZ < blockAccessor.MapSizeZ / ForestWorld.ChunkSize;
            IMapChunk? mapChunk = isInsideWorld ? blockAccessor.GetMapChunk(neighbourX, neighbourZ) : null;
            if (mapChunk?.GetModdata<int[]>(PondModSystem.MagicalNoteKey) is { Length: 3 } note)
            {
                ponds.Add((note[0], note[2]));
            }
        }

        return ponds;
    }

    /// <summary>
    /// Many ferns and flowers with some mushrooms, and reeds and lilies at the water. Like
    /// PlacePlantsAroundGiant, this runs for each chunk around, and each one gets its own part of the circle.
    /// </summary>
    private void PlaceMagicalPlants(ForestWorld world, IMapChunk mapChunk, int middleX, int middleZ, int count, double from, double to, int chunkX, int chunkZ)
    {
        Random plantRandom = new Random(GetChunkSeed(middleX, middleZ) + 2);
        double patchAngle = 0;
        double patchDistance = 0;
        double kind = 0;
        for (int number = 0; number < count; number++)
        {
            // Plants grow in patches of one kind.
            if (number % PlantsPerPatch == 0)
            {
                patchAngle = plantRandom.NextDouble() * 2 * Math.PI;
                patchDistance = Math.Sqrt(from * from + plantRandom.NextDouble() * (to * to - from * from));
                kind = plantRandom.NextDouble();
            }

            int x = middleX + (int)Math.Round(patchDistance * Math.Cos(patchAngle) + 4 * plantRandom.NextDouble() - 2);
            int z = middleZ + (int)Math.Round(patchDistance * Math.Sin(patchAngle) + 4 * plantRandom.NextDouble() - 2);
            double choice = plantRandom.NextDouble();
            if (x / ForestWorld.ChunkSize != chunkX || z / ForestWorld.ChunkSize != chunkZ)
            {
                continue;
            }

            // Only every third try at the water, so that it does not get closed.
            if (choice < 0.33 && waterBanks!.TryPlaceWaterPlant(mapChunk, x, z))
            {
                continue;
            }

            List<Block> plants = kind < 0.5 ? ferns : kind < 0.88 ? localFlowers : localMushrooms;
            if (plants.Count > 0)
            {
                // One patch has only one kind of flower or mushroom.
                TryPlacePlant(world, x, z, plants == ferns ? ChooseFrom(ferns) : plants[(int)(kind * 1000) % plants.Count]);
            }
        }
    }

    // ------------------------------------------------------------------ Choosing plants

    /// <summary>A flower for the climate of this chunk. They grow in patches of one kind.</summary>
    private Block? ChooseFlowerAt(int x, int z)
    {
        const int patchSize = 5;
        return localFlowers.Count == 0 ? null : localFlowers[(x / patchSize + 7 * (z / patchSize)) % localFlowers.Count];
    }

    private void ChooseLocalPlants(float temperature)
    {
        FindPlantsForTemperature(MushroomKinds, temperature, localMushrooms);
        FindPlantsForTemperature(FlowerKinds, temperature, localFlowers);
        mainMushroom = null;
        if (localMushrooms.Count > 0)
        {
            mainMushroom = localMushrooms[areaRandom.NextInt(localMushrooms.Count)];
        }
    }

    private void FindPlantsForTemperature(ClimatePlant[] plants, float temperature, List<Block> result)
    {
        result.Clear();
        foreach (ClimatePlant plant in plants)
        {
            bool isWarmEnough = temperature >= plant.ColdestTemperature;
            bool isCoolEnough = temperature <= plant.WarmestTemperature;
            if (isWarmEnough && isCoolEnough && blockByPlant.TryGetValue(plant, out Block? block))
            {
                result.Add(block);
            }
        }
    }

    private Block? ChooseMushroom()
    {
        if (localMushrooms.Count == 0)
        {
            return null;
        }

        bool wantsMainKind = random.NextFloat() < LocalMushroomChance;
        return wantsMainKind ? mainMushroom : localMushrooms[random.NextInt(localMushrooms.Count)];
    }

    private Block? ChooseFrom(List<Block> plants)
    {
        return plants.Count == 0 ? null : plants[random.NextInt(plants.Count)];
    }

    /// <summary>True inside of a giant stump and in its crack, where the plants of the forest must not grow.</summary>
    private bool IsInGiantStump(int x, int z)
    {
        if (giantStump == null)
        {
            return false;
        }

        int distanceX = x - giantStump.X;
        int distanceZ = z - giantStump.Z;
        return distanceX * distanceX + distanceZ * distanceZ <= StumpDistanceWithoutPlants * StumpDistanceWithoutPlants;
    }

    /// <summary>
    /// Places a plant on a full block of fertile ground. It may replace grass, but nothing else.
    /// The mushrooms are only blocks, without the "mycelium" of the base game that lets them grow
    /// back. Each mycelium is a block entity, and thousands of them would cost memory.
    /// </summary>
    private void TryPlacePlant(ForestWorld world, int x, int z, Block? plant, bool isInStumpAllowed = false)
    {
        int ground = world.GetGroundHeight(x, z);
        bool isInWrongPlace = !isInStumpAllowed && IsInGiantStump(x, z);
        if (plant == null || ground == ForestWorld.UnknownHeight || world.HasFluid(x, ground + 1, z) || isInWrongPlace)
        {
            return;
        }

        Block groundBlock = blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid);
        bool isFullBlock = ForestWorld.HasFullTop(groundBlock);
        if (!isFullBlock || groundBlock.Fertility <= 0)
        {
            return;
        }

        BlockPos position = new BlockPos(x, ground + 1, z, 0);
        Block oldBlock = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        bool isFree = oldBlock.Id == 0 || oldBlock.FirstCodePart() == "tallgrass";

        // Directly below a log or a root, the plant would grow into the wood.
        bool hasRoomAbove = world.CanPlaceAt(position.UpCopy());
        if (isFree && hasRoomAbove && world.IsFreeOfStructures(x, ground, z))
        {
            blockAccessor.SetBlock(plant.Id, position);
        }
    }

    // ------------------------------------------------------------------ Moss carpet

    /// <summary>How closed the carpet is here, from 0 (no moss) to 1 (completely green).</summary>
    /// <param name="coniferShare">0 in a forest of leafy trees, 1 in a forest of conifers.</param>
    private float GetCarpetStrength(int x, int z, float groveStrength, float coniferShare)
    {
        double groveBonus = GameMath.Lerp(GroveCarpetBonusInLeafyForest, GroveCarpetBonus, coniferShare);
        double threshold = CarpetThreshold + LeafyForestPenalty * (1f - coniferShare) - groveBonus * groveStrength;
        double strength = (carpetNoise.Noise(x, z) - threshold) / CarpetEdge;
        float largestAmount = GameMath.Lerp(CarpetAmountInLeafyForest, 1f, coniferShare);
        return (float)GameMath.Clamp(strength, 0.0, 1.0) * largestAmount;
    }

    /// <summary>
    /// How shady the ground is, from 0 (open sky) to 1 (deep shade). The game has already calculated
    /// the sunlight when this step runs, so this only looks up one number.
    /// </summary>
    private float GetShade(int x, int ground, int z)
    {
        int sunlight = blockAccessor.GetLightLevel(new BlockPos(x, ground + 1, z, 0), EnumLightLevelType.OnlySunLight);
        float shade = (SunlightWithoutMoss - sunlight) / (SunlightWithoutMoss - SunlightWithFullMoss);
        return GameMath.Clamp(shade, 0f, 1f);
    }

    /// <summary>Strength of the moss on the ground around monoliths and giant stumps, from 0 to 1.</summary>
    private float GetMonolithMoss(MonolithNote? monolith, GiantNote? colossal, int x, int z)
    {
        float strength = 0f;
        if (monolith != null)
        {
            strength = GetMossInCircle(x - monolith.X, z - monolith.Z, MonolithFullMossDistance, MonolithMossDistance);
        }

        if (colossal != null)
        {
            float colossalStrength = GetMossInCircle(x - colossal.X, z - colossal.Z, ColossalFullMossDistance, ColossalMossDistance);
            strength = Math.Max(strength, colossalStrength);
        }

        if (giantStump != null)
        {
            float stumpStrength = GetMossInCircle(x - giantStump.X, z - giantStump.Z, StumpFullMossDistance, StumpMossDistance);
            strength = Math.Max(strength, stumpStrength);
        }

        foreach ((int pondX, int pondZ) in magicalPonds)
        {
            strength = Math.Max(strength, GetMossInCircle(x - pondX, z - pondZ, PondFullMossDistance, PondMossDistance));
        }

        return strength;
    }

    /// <summary>1 up to the first distance from the middle, and then less and less until the second one.</summary>
    private static float GetMossInCircle(double distanceX, double distanceZ, double fullMossDistance, double mossDistance)
    {
        double distance = Math.Sqrt(distanceX * distanceX + distanceZ * distanceZ);
        double strength = (mossDistance - distance) / (mossDistance - fullMossDistance);
        return (float)GameMath.Clamp(strength, 0.0, 1.0);
    }

    /// <summary>
    /// Strength of the moss around boulders for each column of the chunk, or null without rocks.
    /// </summary>
    /// <param name="bareColumns">Columns of boulders without moss.</param>
    private float[]? GetMossAroundBoulders(RockNotes notes, HashSet<int> bareColumns, int chunkX, int chunkZ)
    {
        if (notes.Columns.Count == 0)
        {
            return null;
        }

        return BoulderMoss.GetStrengths(
            GetColumnIndexes(notes), GetChunkSeed(chunkX, chunkZ), config.ShareOfBouldersWithMossyGround, bareColumns);
    }

    /// <summary>Finds the rock columns of all boulders that have no moss, see BoulderMoss.</summary>
    private HashSet<int> GetBareColumns(RockNotes notes, int chunkX, int chunkZ)
    {
        HashSet<int> wallColumns = new HashSet<int>();
        foreach (RockColumn column in notes.Columns)
        {
            if (column.IsWall)
            {
                wallColumns.Add(column.ColumnIndex);
            }
        }

        return BoulderMoss.GetBareColumns(
            GetColumnIndexes(notes), wallColumns, GetChunkSeed(chunkX, chunkZ), config.ShareOfBouldersWithMoss);
    }

    private static List<int> GetColumnIndexes(RockNotes notes)
    {
        List<int> columnIndexes = new List<int>();
        foreach (RockColumn column in notes.Columns)
        {
            columnIndexes.Add(column.ColumnIndex);
        }

        return columnIndexes;
    }

    private int GetChunkSeed(int chunkX, int chunkZ)
    {
        return GameMath.MurmurHash3(chunkX, serverApi.WorldManager.Seed, chunkZ);
    }

    /// <summary>
    /// Lays the moss carpet with its mushrooms and ferns on forest floor, where it is shady. On other
    /// ground there is only the moss around monoliths and some boulders.
    /// </summary>
    private void LayCarpet(ForestWorld world, IMapChunk mapChunk, int startX, int startZ, float[]? boulderMoss, TrunkCounts[,] nearbyTrunks, MonolithNote? monolith, GiantNote? colossal)
    {
        for (int x = startX; x < startX + ForestWorld.ChunkSize; x++)
        {
            for (int z = startZ; z < startZ + ForestWorld.ChunkSize; z++)
            {
                float groveStrength = world.GetGroveStrength(x, z);
                float coniferShare = ForestKind.GetConiferShare(nearbyTrunks, x - startX, z - startZ);
                float carpetStrength = config.MossCarpets ? GetCarpetStrength(x, z, groveStrength, coniferShare) : 0f;
                int columnIndex = (z - startZ) * ForestWorld.ChunkSize + (x - startX);
                float boulderMossStrength = boulderMoss == null ? 0f : boulderMoss[columnIndex];
                float monolithMoss = GetMonolithMoss(monolith, colossal, x, z);
                if (carpetStrength <= 0f && groveStrength <= 0f && boulderMossStrength <= 0f && monolithMoss <= 0f)
                {
                    continue;
                }

                int ground = world.GetGroundHeight(x, z);
                if (ground == ForestWorld.UnknownHeight)
                {
                    continue;
                }

                BlockPos groundPosition = new BlockPos(x, ground, z, 0);
                Block groundBlock = blockAccessor.GetBlock(groundPosition, BlockLayersAccess.Solid);
                bool isSoil = groundBlock.BlockMaterial == EnumBlockMaterial.Soil;
                if (!isSoil || world.HasFluid(x, ground + 1, z) || !world.IsFreeOfStructures(x, ground, z))
                {
                    continue;
                }

                // The game lays forest floor only around trees that really grew. So this keeps the
                // carpet out of plains and shrubland, and out of places where trees are missing.
                // Half blocks of forest floor from Terrain Slabs have the same first word.
                bool isForestFloor = groundBlock.FirstCodePart() == "forestfloor";
                float forestDensity = isForestFloor ? world.GetForestDensity(mapChunk, x, ground, z) : 0f;
                bool canHaveCarpet = forestDensity > 0f && carpetStrength > 0f;
                float carpetAmount = canHaveCarpet ? carpetStrength * GetShade(x, ground, z) : 0f;
                float mossAmount = Math.Max(monolithMoss, isForestFloor ? carpetAmount : boulderMossStrength);
                if (random.NextFloat() < mossAmount)
                {
                    PutMossOnGround(world, groundPosition, groundBlock, mossAmount);
                    if (carpetAmount > 0f && random.NextFloat() < MushroomGroupChance)
                    {
                        PlaceMushroomGroup(world, startX, startZ, x, z);
                    }
                }

                if (random.NextFloat() < GroveFernChance * groveStrength * forestDensity)
                {
                    TryPlacePlant(world, x, z, ChooseFrom(ferns));
                }
            }
        }
    }

    private void PutMossOnGround(ForestWorld world, BlockPos groundPosition, Block groundBlock, float mossAmount)
    {
        if (world.CanCarryMossOnTop(groundBlock))
        {
            // Closed cushions in the middle of the carpet, patches towards its edge.
            world.AddMoss(groundPosition, random, 1f, fullMossChance: mossAmount);
            return;
        }

        // Moss would float above a half block. Brown forest floor would leave a hole in the green
        // carpet, so make at least that half block grassy.
        bool isForestFloor = groundBlock.Code.Domain == "terrainslabs" && groundBlock.FirstCodePart() == "forestfloor";
        if (isForestFloor && grassyHalfBlock != null)
        {
            blockAccessor.SetBlock(grassyHalfBlock.Id, groundPosition);
        }
    }

    private void PlaceMushroomGroup(ForestWorld world, int startX, int startZ, int middleX, int middleZ)
    {
        // One group has only one kind of mushroom, like in a real forest.
        Block? mushroom = ChooseMushroom();
        int groupSize = SmallestMushroomGroup + random.NextInt(LargestMushroomGroup - SmallestMushroomGroup + 1);
        for (int member = 0; member < groupSize; member++)
        {
            int offsetX = random.NextInt(2 * MushroomGroupRadius + 1) - MushroomGroupRadius;
            int offsetZ = random.NextInt(2 * MushroomGroupRadius + 1) - MushroomGroupRadius;

            // Stay inside this chunk. The neighbour may already be finished.
            int x = GameMath.Clamp(middleX + offsetX, startX, startX + ForestWorld.ChunkSize - 1);
            int z = GameMath.Clamp(middleZ + offsetZ, startZ, startZ + ForestWorld.ChunkSize - 1);
            TryPlacePlant(world, x, z, mushroom);
        }
    }

    // ------------------------------------------------------------------ Rocks

    /// <summary>
    /// Puts the rock back where the game has made a spring in one of Wildwood's rocks. Its water would run over the forest
    /// floor. Rock walls are too common for ForestWorld.KeepSpringsAway, and no water has flowed yet in this step.
    /// </summary>
    private void CloseSprings(RockColumn column, int x, int z)
    {
        Block? rock = null;
        for (int y = column.Ground; y <= column.Top && rock == null; y++)
        {
            Block block = blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Solid);
            rock = block.BlockMaterial == EnumBlockMaterial.Stone && block.EntityClass == null ? block : null;
        }

        for (int y = column.Ground; y <= column.Top && rock != null; y++)
        {
            // All of these blocks were dry rock, so any fluid here is a spring.
            BlockPos position = new BlockPos(x, y, z, 0);
            if (blockAccessor.GetBlock(position, BlockLayersAccess.Fluid).Id != 0
                && blockAccessor.GetBlock(position, BlockLayersAccess.Solid).Id == 0)
            {
                blockAccessor.SetBlock(rock.Id, position);
            }
        }
    }

    private void AddRockMoss(ForestWorld world, RockNotes notes, HashSet<int> bareColumns, int startX, int startZ, float rainfall)
    {
        float normalAmount = rainfall >= LowestRainfallForMuchMoss ? RockMossAmount : RockMossAmountWhenDry;
        foreach (RockColumn column in notes.Columns)
        {
            // Bare boulders go through this too, so that everything after them gets the same random numbers.
            float amount = bareColumns.Contains(column.ColumnIndex) ? 0f : normalAmount;
            (int x, int z) = GetPosition(column.ColumnIndex, startX, startZ);
            if (IsInGiantStump(x, z))
            {
                // The stump has replaced this rock.
                continue;
            }

            CloseSprings(column, x, z);
            for (int y = column.Ground + 1; y <= column.Top; y++)
            {
                world.AddMoss(new BlockPos(x, y, z, 0), random, amount);
            }
        }
    }

    /// <summary>Places a group of mushrooms at a few boulders. Most boulders have none.</summary>
    private void PlaceMushroomsAtBoulders(ForestWorld world, RockNotes notes, int chunkX, int chunkZ)
    {
        int startX = chunkX * ForestWorld.ChunkSize;
        int startZ = chunkZ * ForestWorld.ChunkSize;
        List<int> spots = BoulderMoss.GetMushroomSpots(
            GetColumnIndexes(notes), GetChunkSeed(chunkX, chunkZ), config.ShareOfBouldersWithMushrooms);
        foreach (int columnIndex in spots)
        {
            (int x, int z) = GetPosition(columnIndex, startX, startZ);
            PlaceMushroomGroup(world, startX, startZ, x, z);
        }
    }

    // ------------------------------------------------------------------ Monoliths

    /// <summary>
    /// Adds moss to the full blocks of a monolith, and a ring of mushrooms and ferns around it. The
    /// chiselled blocks already got their moss when they were placed.
    /// </summary>
    private void DecorateMonolith(ForestWorld world, MonolithNote monolith)
    {
        for (int offsetX = -Monolith.Reach; offsetX <= Monolith.Reach; offsetX++)
        {
            for (int offsetZ = -Monolith.Reach; offsetZ <= Monolith.Reach; offsetZ++)
            {
                for (int y = monolith.Ground + 1; y <= monolith.Top; y++)
                {
                    BlockPos position = new BlockPos(monolith.X + offsetX, y, monolith.Z + offsetZ, 0);
                    Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
                    if (block.Code != null && block.FirstCodePart() == "rock")
                    {
                        world.AddMoss(position, random, MonolithMossAmount);
                    }
                }
            }
        }

        // All mushrooms of the ring are of one kind. A few are missing, so it looks natural.
        Block? mushroom = ChooseMushroom();
        for (int number = 0; number < MonolithMushrooms; number++)
        {
            bool isGap = random.NextFloat() < MonolithMushroomGapChance;
            float angle = (number + random.NextFloat() * 0.6f) * GameMath.TWOPI / MonolithMushrooms;
            float distance = MonolithRingDistance + (random.NextFloat() - 0.5f) * 1.5f;
            if (!isGap)
            {
                PlaceBesideMonolith(world, monolith, angle, distance, mushroom);
            }
        }

        for (int number = 0; number < MonolithFerns; number++)
        {
            float angle = random.NextFloat() * GameMath.TWOPI;
            float distance = MonolithRingDistance + (random.NextFloat() - 0.4f) * 4f;
            PlaceBesideMonolith(world, monolith, angle, distance, ChooseFrom(ferns));
        }
    }

    private void PlaceBesideMonolith(ForestWorld world, MonolithNote monolith, float angle, float distance, Block? plant)
    {
        int x = monolith.X + (int)Math.Round(Math.Cos(angle) * distance);
        int z = monolith.Z + (int)Math.Round(Math.Sin(angle) * distance);

        // Stay inside this chunk. The neighbour may already be finished.
        bool isInOurChunk = x / ForestWorld.ChunkSize == monolith.X / ForestWorld.ChunkSize
            && z / ForestWorld.ChunkSize == monolith.Z / ForestWorld.ChunkSize;
        if (isInOurChunk)
        {
            TryPlacePlant(world, x, z, plant);
        }
    }

    /// <summary>
    /// Puts mushrooms and ferns into the clearing of a colossal monolith or giant stump.
    /// The clearing reaches into the neighbour chunks. So this runs for each of them, and each one
    /// only gets the plants that lie inside of it.
    /// </summary>
    private void PlacePlantsAroundGiant(ForestWorld world, GiantNote giant, int mushrooms, int fernCount, float ringDistance, int chunkX, int chunkZ)
    {
        // These random numbers start with the place of the giant. So all chunks around it calculate
        // the same circle of plants.
        Random plantRandom = new Random(GetChunkSeed(giant.X, giant.Z));
        for (int number = 0; number < mushrooms + fernCount; number++)
        {
            bool isMushroom = number < mushrooms;
            double evenAngle = number * 2 * Math.PI / mushrooms;
            double randomAngle = plantRandom.NextDouble() * 2 * Math.PI;
            double randomDistance = plantRandom.NextDouble() - 0.5;

            // The mushrooms stand in a loose ring, and the ferns anywhere between it and the trees.
            double angle = isMushroom ? evenAngle + 0.1 * randomDistance : randomAngle;
            double distance = ringDistance + randomDistance * (isMushroom ? 2.0 : 9.0);
            int x = giant.X + (int)Math.Round(Math.Cos(angle) * distance);
            int z = giant.Z + (int)Math.Round(Math.Sin(angle) * distance);
            bool isInOurChunk = x / ForestWorld.ChunkSize == chunkX && z / ForestWorld.ChunkSize == chunkZ;
            if (isInOurChunk)
            {
                TryPlacePlant(world, x, z, isMushroom ? ChooseMushroom() : ChooseFrom(ferns));
            }
        }
    }

    /// <summary>A few mushrooms and ferns on the ground in the hollow of a giant stump.</summary>
    private void PlacePlantsInStump(ForestWorld world, GiantNote stump)
    {
        Random plantRandom = new Random(GetChunkSeed(stump.X, stump.Z) + 1);
        for (int number = 0; number < PlantsInStump; number++)
        {
            double angle = plantRandom.NextDouble() * 2 * Math.PI;
            double distance = 1.5 + 3 * plantRandom.NextDouble();
            int x = stump.X + (int)Math.Round(Math.Cos(angle) * distance);
            int z = stump.Z + (int)Math.Round(Math.Sin(angle) * distance);
            TryPlacePlant(world, x, z, number % 3 == 0 ? ChooseFrom(ferns) : ChooseMushroom(), isInStumpAllowed: true);
        }
    }

    /// <summary>Adds moss to the full blocks of a colossal monolith.</summary>
    private void AddColossalMoss(ForestWorld world, GiantNote colossal)
    {
        int reach = ColossalMonolith.Reach;
        for (int offsetX = -reach; offsetX <= reach; offsetX++)
        {
            for (int offsetZ = -reach; offsetZ <= reach; offsetZ++)
            {
                int x = colossal.X + offsetX;
                int z = colossal.Z + offsetZ;
                for (int up = 0; up <= ColossalMonolith.FreeHeight; up++)
                {
                    BlockPos position = new BlockPos(x, colossal.Ground + 1 + up, z, 0);
                    Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
                    if (block.Code == null || block.FirstCodePart() != "rock")
                    {
                        continue;
                    }

                    Block blockAbove = blockAccessor.GetBlock(position.UpCopy(), BlockLayersAccess.Solid);
                    bool isLedge = blockAbove.Id == 0;
                    world.AddMoss(position, random, isLedge ? ColossalLedgeMossAmount : ColossalMonolith.GetSideMoss(up));
                }
            }
        }
    }

    /// <summary>Half blocks of rock around large rocks, and ferns and flowers around all.</summary>
    private void DecorateRockFeet(ForestWorld world, RockNotes notes, int startX, int startZ)
    {
        foreach (RockFoot foot in notes.Feet)
        {
            (int x, int z) = GetPosition(foot.ColumnIndex, startX, startZ);
            bool wantsHalfBlock = random.NextFloat() < FootHalfBlockChance;
            if (foot.RockId != 0 && wantsHalfBlock && TryPlaceHalfRock(world, x, z, foot.RockId))
            {
                continue;
            }

            // One random number decides between the two kinds of plants, or none.
            float choice = random.NextFloat();
            if (choice < FootFernChance)
            {
                TryPlacePlant(world, x, z, ChooseFrom(ferns));
            }
            else if (choice < FootFernChance + FootFlowerChance)
            {
                TryPlacePlant(world, x, z, ChooseFrom(localFlowers));
            }
        }
    }

    private bool TryPlaceHalfRock(ForestWorld world, int x, int z, int rockId)
    {
        Block? halfRock = world.FindHalfBlock(serverApi.World.GetBlock(rockId));
        int ground = world.GetGroundHeight(x, z);
        if (halfRock == null || ground == ForestWorld.UnknownHeight || IsInGiantStump(x, z))
        {
            return false;
        }

        // The half block needs a full block below it, or there would be a gap.
        Block groundBlock = blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid);
        BlockPos position = new BlockPos(x, ground + 1, z, 0);
        bool isFullBlock = ForestWorld.HasFullTop(groundBlock);
        if (!isFullBlock || !world.HasSolidGround(x, ground, z) || !world.CanPlaceAt(position) || !world.IsFreeOfStructures(x, ground, z))
        {
            return false;
        }

        blockAccessor.SetBlock(halfRock.Id, position);
        world.RemovePlant(x, ground + 2, z);
        return true;
    }

    private static (int X, int Z) GetPosition(int columnIndex, int startX, int startZ)
    {
        int localX = columnIndex % ForestWorld.ChunkSize;
        int localZ = columnIndex / ForestWorld.ChunkSize;
        return (startX + localX, startZ + localZ);
    }
}
