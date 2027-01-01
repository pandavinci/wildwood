using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// First step, before trees grow: rolling ground, boulders and big rock walls.
/// Trees, ferns and grass of the base game then grow on top of it by themselves.
/// Moss and plants around the rocks come much later, see ForestFloorModSystem.
/// </summary>
public class ForestGroundModSystem : ModSystem
{
    // ---- Rolling ground ----
    // Average distance between two bumps, in blocks.
    private const double BumpSpacing = 13.0;

    // The highest bump, in blocks.
    private const int HighestBump = 2;

    // The noise goes from 0 to 1. Ground is raised where it is above this value.
    private const double BumpThreshold = 0.42;

    // No bumps this close to water, so river banks and shallows stay as River Atlas made them.
    private const int DistanceToWater = 6;

    // ---- Boulders ----
    // Average number per chunk (32 x 32 blocks) in dense forest. Plains and warm forests get fewer.
    private const float BouldersPerChunk = 0.45f;

    // Inside a grove there are up to this many times more.
    private const float GroveMultiplier = 2.5f;

    // Rougher rocks have a higher value.
    private const double RockRoughness = 0.7;

    // If the ground below a boulder drops more than this, it is a cliff edge and gets none.
    private const int SteepestGroundUnderBoulder = 3;

    // Boulders at least this high count as large. They get half blocks around their foot.
    private const int LargeBoulderHeight = 3;

    // Decides which boulders people left in cities and fields, see MonolithSites.GetRandomNumber.
    private const int BoulderQuestion = 600;

    // Plants grow around a rock up to this distance.
    private const int FootWidth = 2;

    // ---- Rock walls ----
    // Average number per chunk in dense forest. 0.025 means one in 40 chunks.
    private const float RockWallsPerChunk = 0.025f;

    // Soil lies on the rock wall where the noise is above this value. Grass and trees can grow there.
    private const double SoilOnWallThreshold = 0.62;

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private LCGRandom random = null!;
    private LCGRandom rockWallRandom = null!;
    private NormalizedSimplexNoise bumpNoise = null!;
    private NormalizedSimplexNoise rockNoise = null!;
    private NormalizedSimplexNoise rockWallNoise = null!;
    private WildwoodConfig config = null!;
    private bool hasLoggedError;

    // For each soil block that may be raised: the grassless block that goes below it.
    private readonly Dictionary<int, int> fillBlockBySoilBlock = new Dictionary<int, int>();

    // Rock columns of the current chunk: which rock it is, and whether it belongs to a large one.
    private readonly Dictionary<(int X, int Z), (int RockId, bool IsLarge)> rockColumns = new Dictionary<(int, int), (int, bool)>();

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // The game starts mod systems in this order. 0.6 is after its structures (0.3 to 0.5) and ponds (0.4).
    public override double ExecuteOrder()
    {
        return 0.6;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");

        // TerrainFeatures runs before Vegetation. All rivers already exist at this point.
        // The game's ground height map is still updated after this step, so Terrain Slabs sees
        // the bumps and rounds them off with half blocks later.
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.TerrainFeatures, "standard");
    }

    private void Initialize()
    {
        long seed = serverApi.WorldManager.Seed;
        random = new LCGRandom(seed + 52001);
        rockWallRandom = new LCGRandom(seed + 52004);
        bumpNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / BumpSpacing, 0.4, seed + 52002);
        rockNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / 4.0, 0.5, seed + 52003);
        rockWallNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / 7.0, 0.5, seed + 52005);
        forestWorld = new ForestWorld(serverApi, blockAccessor);

        fillBlockBySoilBlock.Clear();
        foreach (Block block in serverApi.World.Blocks)
        {
            if (block?.Code == null || block.Code.Domain != "game")
            {
                continue;
            }

            // Only plain soil. Its code looks like "soil-medium-normal" (fertility, grass cover).
            // The brown "forestfloor" does not exist yet. The game makes it later, below its trees.
            if (block.FirstCodePart() != "soil")
            {
                continue;
            }

            Block? grasslessSoil = serverApi.World.GetBlock(block.CodeWithVariant("grasscoverage", "none"));
            if (grasslessSoil != null)
            {
                fillBlockBySoilBlock[block.Id] = grasslessSoil.Id;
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
                Mod.Logger.Error("Decorating the ground failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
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

        random.InitPositionSeed(request.ChunkX, request.ChunkZ);
        rockColumns.Clear();
        RockNotes notes = new RockNotes();

        // The bumps also look at columns just outside of this chunk, hence the margin.
        // The clearing of a colossal monolith or giant stump may already be known here, if a neighbour
        // chunk was first. Ignore it, or the bumps would end in a step at the border between the chunks.
        world.LoadNearbyStructures(request.ChunkX, request.ChunkZ, HighestBump, ignoreGiants: true);

        if (config.RollingGround)
        {
            RaiseBumps(world, mapChunk, startX, startZ);
        }

        if (config.RockWalls)
        {
            PlaceRockWalls(world, mapChunk, request.ChunkX, request.ChunkZ, notes);
        }

        PlaceBoulders(world, mapChunk, startX, startZ, notes);
        AddRockFeet(startX, startZ, notes);
        notes.Save(mapChunk);
    }

    // ------------------------------------------------------------------ Rolling ground

    private void RaiseBumps(ForestWorld world, IMapChunk mapChunk, int startX, int startZ)
    {
        bool[,] isWater = FindWater(world, startX, startZ);
        bool[,] isFixed = FindFixedColumns(world, startX, startZ);

        for (int localX = 0; localX < ForestWorld.ChunkSize; localX++)
        {
            for (int localZ = 0; localZ < ForestWorld.ChunkSize; localZ++)
            {
                int x = startX + localX;
                int z = startZ + localZ;

                double noise = bumpNoise.Noise(x, z);
                if (noise <= BumpThreshold)
                {
                    continue;
                }

                int ground = world.GetGroundHeight(x, z);
                if (ground == ForestWorld.UnknownHeight)
                {
                    continue;
                }

                // The bumps fade out towards the forest edge, so they never end in a step.
                float forestDensity = world.GetForestDensity(mapChunk, x, ground, z);
                double bumpShape = (noise - BumpThreshold) / (1.0 - BumpThreshold);
                double wantedHeight = bumpShape * (HighestBump + 1.5) * forestDensity;
                int raiseBy = Math.Min((int)wantedHeight, HighestBump);
                if (raiseBy == 0 || HasMarkedColumnNearby(isWater, localX, localZ, DistanceToWater, DistanceToWater))
                {
                    continue;
                }

                // Sand, rock, houses and so on stay as they are. Next to them the soil stays low
                // too, and rises by only one block per block of distance. Otherwise there would be
                // pits and walls. Example: directly next to sand it rises by 0, one further by 1.
                for (int distance = HighestBump; distance >= 1; distance--)
                {
                    if (HasMarkedColumnNearby(isFixed, localX, localZ, HighestBump, distance))
                    {
                        raiseBy = Math.Min(raiseBy, distance - 1);
                    }
                }

                if (raiseBy > 0)
                {
                    RaiseColumn(x, ground, z, raiseBy);
                }
            }
        }
    }

    /// <summary>Marks the water in this chunk and in a border around it.</summary>
    private static bool[,] FindWater(ForestWorld world, int startX, int startZ)
    {
        int sizeWithBorder = ForestWorld.ChunkSize + 2 * DistanceToWater;
        bool[,] isWater = new bool[sizeWithBorder, sizeWithBorder];
        for (int indexX = 0; indexX < sizeWithBorder; indexX++)
        {
            for (int indexZ = 0; indexZ < sizeWithBorder; indexZ++)
            {
                int x = startX + indexX - DistanceToWater;
                int z = startZ + indexZ - DistanceToWater;
                int ground = world.GetGroundHeight(x, z);

                // Unknown ground counts as water, which means: keep away from it.
                isWater[indexX, indexZ] = ground == ForestWorld.UnknownHeight || world.HasFluid(x, ground + 1, z);
            }
        }

        return isWater;
    }

    /// <summary>Marks the columns that can't be raised, in this chunk and in a border around it.</summary>
    private bool[,] FindFixedColumns(ForestWorld world, int startX, int startZ)
    {
        int sizeWithBorder = ForestWorld.ChunkSize + 2 * HighestBump;
        bool[,] isFixed = new bool[sizeWithBorder, sizeWithBorder];
        for (int indexX = 0; indexX < sizeWithBorder; indexX++)
        {
            for (int indexZ = 0; indexZ < sizeWithBorder; indexZ++)
            {
                int x = startX + indexX - HighestBump;
                int z = startZ + indexZ - HighestBump;
                isFixed[indexX, indexZ] = !CanBeRaised(world, x, z);
            }
        }

        return isFixed;
    }

    /// <summary>
    /// True if this column is soil with only simple plants on it. The answer must be the same before
    /// and after a column was raised, because the neighbour chunk may already be finished.
    /// That is why soil above the old surface is fine here.
    /// </summary>
    private bool CanBeRaised(ForestWorld world, int x, int z)
    {
        int oldGround = world.GetMapHeight(x, z);
        if (oldGround == ForestWorld.UnknownHeight || !world.IsFreeOfStructures(x, oldGround, z))
        {
            return false;
        }

        Block groundBlock = blockAccessor.GetBlock(new BlockPos(x, oldGround, z, 0), BlockLayersAccess.Solid);
        if (!fillBlockBySoilBlock.ContainsKey(groundBlock.Id))
        {
            return false;
        }

        // There must be room for the raised ground, for a plant, and one block of air above it.
        for (int height = 1; height <= HighestBump + 2; height++)
        {
            Block block = blockAccessor.GetBlock(new BlockPos(x, oldGround + height, z, 0));
            bool isSimplePlant = block.BlockMaterial == EnumBlockMaterial.Plant && block.EntityClass == null;
            bool isRaisedSoil = fillBlockBySoilBlock.ContainsKey(block.Id);
            if (block.Id != 0 && !isSimplePlant && !isRaisedSoil)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Looks for a marked column in the square around one of the given columns.</summary>
    /// <param name="border">Width of the border that the array has around the chunk.</param>
    /// <param name="distance">How far to look in each direction. At most as far as the border.</param>
    private static bool HasMarkedColumnNearby(bool[,] isMarked, int localX, int localZ, int border, int distance)
    {
        int middleX = localX + border;
        int middleZ = localZ + border;
        for (int indexX = middleX - distance; indexX <= middleX + distance; indexX++)
        {
            for (int indexZ = middleZ - distance; indexZ <= middleZ + distance; indexZ++)
            {
                if (isMarked[indexX, indexZ])
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Lifts the grass block and the plant on it, and fills the space below with plain soil.</summary>
    private void RaiseColumn(int x, int ground, int z, int raiseBy)
    {
        BlockPos position = new BlockPos(x, ground, z, 0);
        Block topBlock = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        if (!fillBlockBySoilBlock.TryGetValue(topBlock.Id, out int fillBlockId))
        {
            return;
        }

        // A tall plant has two halves, so move both.
        Block plant = blockAccessor.GetBlock(new BlockPos(x, ground + 1, z, 0), BlockLayersAccess.Solid);
        Block upperPlantHalf = blockAccessor.GetBlock(new BlockPos(x, ground + 2, z, 0), BlockLayersAccess.Solid);

        for (int height = 0; height < raiseBy; height++)
        {
            position.Y = ground + height;
            blockAccessor.SetBlock(fillBlockId, position);
        }

        position.Y = ground + raiseBy;
        blockAccessor.SetBlock(topBlock.Id, position);

        position.Y = ground + raiseBy + 1;
        blockAccessor.SetBlock(plant.Id, position);

        position.Y = ground + raiseBy + 2;
        blockAccessor.SetBlock(upperPlantHalf.Id, position);
    }

    // ------------------------------------------------------------------ Boulders

    private void PlaceBoulders(ForestWorld world, IMapChunk mapChunk, int startX, int startZ, RockNotes notes)
    {
        // The middle of the chunk decides how many boulders there are.
        int middleX = startX + ForestWorld.ChunkSize / 2;
        int middleZ = startZ + ForestWorld.ChunkSize / 2;
        int middleHeight = world.GetGroundHeight(middleX, middleZ);
        if (middleHeight == ForestWorld.UnknownHeight)
        {
            return;
        }

        float rockDensity = world.GetRockDensity(mapChunk, middleX, middleHeight, middleZ);
        float groveBonus = 1f + (GroveMultiplier - 1f) * world.GetGroveStrength(middleX, middleZ);
        int boulderCount = GameMath.RoundRandom(random, BouldersPerChunk * rockDensity * groveBonus * (float)config.BoulderAmount);
        for (int boulder = 0; boulder < boulderCount; boulder++)
        {
            float width = 1.5f + random.NextFloat() * 2.2f;
            float length = width * (0.8f + random.NextFloat() * 0.6f);
            float height = 1.2f + random.NextFloat() * width;
            TryPlaceBoulder(world, mapChunk, startX, startZ, length, width, height, notes);
        }
    }

    /// <summary>
    /// Places one boulder that is partly buried. Seen from above it is a rough ellipse with
    /// a random direction.
    /// </summary>
    private void TryPlaceBoulder(ForestWorld world, IMapChunk mapChunk, int startX, int startZ, float length, float width, float height, RockNotes notes)
    {
        // Keep the whole boulder and the plants around it inside this chunk.
        // The neighbour chunk may still get a house.
        int reach = (int)Math.Ceiling(Math.Max(length, width) * 1.25f);
        int reachWithFoot = reach + FootWidth;
        int freeRange = ForestWorld.ChunkSize - 2 * reachWithFoot;
        float angle = random.NextFloat() * GameMath.PI;
        int randomX = random.NextInt(ForestWorld.ChunkSize);
        int randomZ = random.NextInt(ForestWorld.ChunkSize);
        if (freeRange < 1)
        {
            return;
        }

        int centerX = startX + reachWithFoot + randomX % freeRange;
        int centerZ = startZ + reachWithFoot + randomZ % freeRange;
        int centerGround = world.GetGroundHeight(centerX, centerZ);
        if (centerGround == ForestWorld.UnknownHeight)
        {
            return;
        }

        Block? rock = FindLocalRock(mapChunk, centerX, centerGround, centerZ);
        if (rock == null)
        {
            return;
        }

        float cosine = GameMath.Cos(angle);
        float sine = GameMath.Sin(angle);

        int landUse = world.Humans.GetLandUse(centerX, centerZ);
        bool isAmongPeople = landUse != HumanTraces.Wilderness;

        // First plan all columns. If one of them does not fit, nothing gets placed.
        List<(int X, int Ground, int Top, int Z)> columns = new List<(int, int, int, int)>();
        int highestTop = centerGround;
        for (int offsetX = -reach; offsetX <= reach; offsetX++)
        {
            for (int offsetZ = -reach; offsetZ <= reach; offsetZ++)
            {
                // Turn the offset, to measure along and across the boulder.
                float along = offsetX * cosine + offsetZ * sine;
                float across = offsetZ * cosine - offsetX * sine;

                // 0 is the middle of the boulder, 1 is its edge. The noise makes the edge uneven.
                int x = centerX + offsetX;
                int z = centerZ + offsetZ;
                double alongPart = (along / length) * (along / length);
                double acrossPart = (across / width) * (across / width);
                double roughness = (rockNoise.Noise(x, z) - 0.5) * RockRoughness;
                double distance = alongPart + acrossPart + roughness;
                if (distance >= 1.0 || alongPart + acrossPart > 1.5)
                {
                    continue;
                }

                int ground = world.GetGroundHeight(x, z);
                bool isTooSteep = centerGround - ground > SteepestGroundUnderBoulder;
                if (isTooSteep || !CanCarryRock(world, x, ground, z, ignoreFields: isAmongPeople) || rockColumns.ContainsKey((x, z)))
                {
                    return;
                }

                double rockHeight = height * Math.Sqrt(1.0 - Math.Max(0.0, distance));
                int top = centerGround + (int)Math.Round(rockHeight);
                highestTop = Math.Max(highestTop, top);
                if (top > ground)
                {
                    columns.Add((x, ground, top, z));
                }
            }
        }

        bool isLarge = highestTop - centerGround >= LargeBoulderHeight;
        int randomNumber = MonolithSites.GetRandomNumber(serverApi.WorldManager.Seed, centerX, centerZ, BoulderQuestion);
        bool isKept = HumanTraces.KeepsBoulder(landUse, isLarge, randomNumber);
        if (!isKept || columns.Exists(column => IsBuiltByPeople(world, column.X, column.Ground, column.Z)))
        {
            return;
        }

        foreach ((int x, int ground, int top, int z) in columns)
        {
            BuildRockColumn(world, rock, x, ground, top, z, isLarge, isWall: false, notes);
        }
    }

    /// <summary>
    /// True in a city or on farmland, if this column is a street, a wall, a stone pile or tilled earth
    /// and not plain soil. The low walls of the fields are not in the game's list of structures.
    /// </summary>
    private bool IsBuiltByPeople(ForestWorld world, int x, int ground, int z)
    {
        if (world.Humans.GetLandUse(x, z) == HumanTraces.Wilderness)
        {
            return false;
        }

        // Tilled earth has extra data, which would stay behind when a rock replaces the block.
        Block surface = blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid);
        bool isPlainSoil = surface.BlockMaterial == EnumBlockMaterial.Soil && surface.EntityClass == null;
        return !isPlainSoil || !world.CanPlaceAt(new BlockPos(x, ground + 1, z, 0));
    }

    // ------------------------------------------------------------------ Rock walls

    /// <summary>
    /// Builds the parts of all rock walls that lie in this chunk. A wall can start in this chunk or
    /// in one of its 8 neighbours. The random numbers of a wall come from the chunk it starts in,
    /// so every chunk that helps to build it knows exactly the same wall.
    /// </summary>
    private void PlaceRockWalls(ForestWorld world, IMapChunk mapChunk, int chunkX, int chunkZ, RockNotes notes)
    {
        for (int originChunkX = chunkX - 1; originChunkX <= chunkX + 1; originChunkX++)
        {
            for (int originChunkZ = chunkZ - 1; originChunkZ <= chunkZ + 1; originChunkZ++)
            {
                RockFormation? wall = PlanRockWall(world, originChunkX, originChunkZ);
                if (wall != null)
                {
                    BuildPartOfRockWall(world, mapChunk, chunkX, chunkZ, wall.Value, notes);
                }
            }
        }
    }

    /// <summary>Decides whether a wall starts in a chunk, and what it looks like.</summary>
    private RockFormation? PlanRockWall(ForestWorld world, int originChunkX, int originChunkZ)
    {
        bool isInsideWorld = originChunkX >= 0 && originChunkZ >= 0;
        IMapChunk? originMapChunk = isInsideWorld ? blockAccessor.GetMapChunk(originChunkX, originChunkZ) : null;
        if (originMapChunk == null)
        {
            return null;
        }

        rockWallRandom.InitPositionSeed(originChunkX, originChunkZ);
        int centerX = originChunkX * ForestWorld.ChunkSize + rockWallRandom.NextInt(ForestWorld.ChunkSize);
        int centerZ = originChunkZ * ForestWorld.ChunkSize + rockWallRandom.NextInt(ForestWorld.ChunkSize);

        // Use the sea level here and not the ground. The ground may change between two chunks
        // asking, and then only one half of the wall would get built.
        int seaLevel = serverApi.World.SeaLevel;
        float rockDensity = world.GetRockDensity(originMapChunk, centerX, seaLevel, centerZ);
        if (rockWallRandom.NextFloat() >= RockWallsPerChunk * rockDensity)
        {
            return null;
        }

        // Every chunk asks about the same middle, so all of them agree.
        if (world.Humans.GetLandUse(centerX, centerZ) == HumanTraces.City)
        {
            return null;
        }

        double angle = rockWallRandom.NextFloat() * Math.PI;
        double halfLength = 7.0 + rockWallRandom.NextFloat() * 8.0;
        double halfThickness = 1.5 + rockWallRandom.NextFloat() * 1.5;

        // The top edge is uneven, so most of the wall is 6 to 14 blocks high.
        double height = 9.0 + rockWallRandom.NextFloat() * 5.0;
        return new RockFormation(centerX, centerZ, angle, halfLength, halfThickness, height);
    }

    private void BuildPartOfRockWall(ForestWorld world, IMapChunk mapChunk, int chunkX, int chunkZ, RockFormation wall, RockNotes notes)
    {
        int startX = chunkX * ForestWorld.ChunkSize;
        int startZ = chunkZ * ForestWorld.ChunkSize;
        for (int x = startX; x < startX + ForestWorld.ChunkSize; x++)
        {
            for (int z = startZ; z < startZ + ForestWorld.ChunkSize; z++)
            {
                int height = wall.GetHeight(x, z, rockWallNoise.Noise);
                if (height <= 0 || rockColumns.ContainsKey((x, z)))
                {
                    continue;
                }

                // Leave out single columns that don't fit, for example in a river.
                int ground = world.GetGroundHeight(x, z);
                if (!CanCarryRock(world, x, ground, z))
                {
                    continue;
                }

                Block? rock = FindLocalRock(mapChunk, x, ground, z);
                if (rock == null)
                {
                    continue;
                }

                // Remember the grass block before the rock replaces it.
                BlockPos groundPosition = new BlockPos(x, ground, z, 0);
                Block groundBlock = blockAccessor.GetBlock(groundPosition, BlockLayersAccess.Solid);
                int top = ground + height;
                BuildRockColumn(world, rock, x, ground, top, z, isLarge: true, isWall: true, notes);

                // Put soil on some ledges, so that grass, ferns and trees can grow on the wall.
                bool hasSoil = rockNoise.Noise(x, z) > SoilOnWallThreshold;
                BlockPos topPosition = new BlockPos(x, top, z, 0);
                bool isRockOnTop = blockAccessor.GetBlock(topPosition, BlockLayersAccess.Solid).Id == rock.Id;
                if (hasSoil && isRockOnTop && fillBlockBySoilBlock.ContainsKey(groundBlock.Id))
                {
                    blockAccessor.SetBlock(groundBlock.Id, topPosition);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Shared by all rocks

    /// <summary>True if there is firm, dry and free ground here, and no cave right below it.</summary>
    private static bool CanCarryRock(ForestWorld world, int x, int ground, int z, bool ignoreFields = false)
    {
        return ground != ForestWorld.UnknownHeight
            && !world.HasFluid(x, ground + 1, z)
            && world.HasSolidGround(x, ground, z)
            && world.IsFreeOfStructures(x, ground, z, ignoreFields);
    }

    /// <summary>
    /// Builds one column of rock and writes it down for the moss. The top ground block is replaced
    /// too, so the rock looks buried.
    /// </summary>
    private void BuildRockColumn(ForestWorld world, Block rock, int x, int ground, int top, int z, bool isLarge, bool isWall, RockNotes notes)
    {
        for (int y = ground; y <= top; y++)
        {
            BlockPos position = new BlockPos(x, y, z, 0);
            if (y > ground && !world.CanPlaceAt(position))
            {
                // Something is in the way. Stop here, or the rest of the column would float.
                top = y - 1;
                break;
            }

            blockAccessor.SetBlock(rock.Id, position);
        }

        world.RemovePlant(x, top + 1, z);
        rockColumns[(x, z)] = (rock.Id, isLarge);
        notes.Columns.Add(new RockColumn(GetColumnIndex(x, z), ground, top, isWall));
    }

    /// <summary>Writes down the open columns around all rocks. Plants and half blocks go there later.</summary>
    private void AddRockFeet(int startX, int startZ, RockNotes notes)
    {
        if (rockColumns.Count == 0)
        {
            return;
        }

        for (int x = startX; x < startX + ForestWorld.ChunkSize; x++)
        {
            for (int z = startZ; z < startZ + ForestWorld.ChunkSize; z++)
            {
                if (rockColumns.ContainsKey((x, z)))
                {
                    continue;
                }

                bool isNearRock = false;
                int largeRockId = 0;
                for (int offsetX = -FootWidth; offsetX <= FootWidth; offsetX++)
                {
                    for (int offsetZ = -FootWidth; offsetZ <= FootWidth; offsetZ++)
                    {
                        if (!rockColumns.TryGetValue((x + offsetX, z + offsetZ), out (int RockId, bool IsLarge) rock))
                        {
                            continue;
                        }

                        isNearRock = true;

                        // Half blocks must touch the rock with a side, not just with a corner.
                        bool touchesRock = Math.Abs(offsetX) + Math.Abs(offsetZ) == 1;
                        if (touchesRock && rock.IsLarge)
                        {
                            largeRockId = rock.RockId;
                        }
                    }
                }

                if (isNearRock)
                {
                    notes.Feet.Add(new RockFoot(GetColumnIndex(x, z), largeRockId));
                }
            }
        }
    }

    private static int GetColumnIndex(int x, int z)
    {
        return (z % ForestWorld.ChunkSize) * ForestWorld.ChunkSize + (x % ForestWorld.ChunkSize);
    }

    /// <summary>Returns the rock that lies under this spot, for example granite, or null.</summary>
    private Block? FindLocalRock(IMapChunk mapChunk, int x, int ground, int z)
    {
        Block? topRock = serverApi.World.GetBlock(mapChunk.TopRockIdMap[GetColumnIndex(x, z)]);
        if (IsNaturalRock(topRock))
        {
            return topRock;
        }

        // Some terrain mods may not fill that map. Then look below the soil instead.
        for (int depth = 1; depth <= 12 && ground - depth > 0; depth++)
        {
            Block block = blockAccessor.GetBlock(new BlockPos(x, ground - depth, z, 0));
            if (IsNaturalRock(block))
            {
                return block;
            }
        }

        return null;
    }

    private static bool IsNaturalRock(Block? block)
    {
        return block?.Code != null && block.FirstCodePart() == "rock";
    }
}
