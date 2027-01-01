using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Digs animal dens straight into slopes, or below level ground: burrows, wolf dens and bear dens.
/// No animals are placed. The dens come before the trees, and the game keeps trees away.
/// </summary>
public class DenModSystem : ModSystem
{
    // See MonolithSites.GetRandomNumber. Each size has its own number.
    private const int DenQuestion = 710;

    private const int Attempts = 12;
    private const int Directions = 16;
    private const float LowestForestDensity = 0.3f;

    // The ground before the opening may be this much lower than the floor, so that animals get in.
    private const int LargestStepAtMouth = 1;

    // Free space between the den and the edge of its chunk. The bumps of the neighbour chunks look this
    // far, and all other props keep 3 blocks away from structures.
    private const int DistanceToChunkEdge = 3;

    private const float ScatteredBeddingChance = 0.12f;
    private const float WornGroundChance = 0.65f;

    /// <summary>
    /// Saved with the chunk of a den: x, height of the floor, z, the direction of the opening in 1/16 of a
    /// circle, and the place of its kind in DenKind.All. The last number is missing before 0.8.1.
    /// </summary>
    public const string NoteKey = "wildwood-den";

    /// <summary>The name in the game's list of structures. Saved with the world, so never change it.</summary>
    public const string StructureCode = "wildwood:den";

    /// <summary>Saved with the world. TreeRoot also recognizes the rocks at a den by it.</summary>
    public const string BlockName = "Dug earth\nThe claws of an animal made this";

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private ForestWorld? forestWorld;
    private LCGRandom random = null!;
    private bool hasLoggedError;

    private Block? chiselled;
    private Block? soil;
    private Block? bedding;
    private Block? wornEarth;
    private Block? stick;
    private Block? root;

    // What an animal has left in its den, from the largest to the smallest.
    private readonly List<Block> remains = new List<Block>();

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // After ForestGroundModSystem (0.6), and before GiantSiteModSystem (0.65).
    public override double ExecuteOrder()
    {
        return 0.62;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        if (!WildwoodConfigFile.Get(api).AnimalDens)
        {
            return;
        }

        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.TerrainFeatures, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 58002);
        chiselled = forestWorld.FindBlock("chiseledblock");
        soil = forestWorld.FindBlock("soil-medium-none");
        bedding = forestWorld.FindBlock("strawbedding");
        wornEarth = forestWorld.FindBlock("packeddirt-trampledearth");
        stick = forestWorld.FindBlock("loosestick-free");
        root = forestWorld.FindBlock("debarkedlog-aged-ud");
        remains.Clear();
        foreach (string code in new[] { "bonyremains-ribcage", "drycarcass-medium", "drycarcass-small", "bonyremains-cowskull-up", "drycarcass-tiny" })
        {
            Block? block = forestWorld.FindBlock(code);
            if (block != null)
            {
                remains.Add(block);
            }
        }
    }

    /// <summary>The kind of den a chunk looks for a place for, as its place in DenKind.All, or -1.</summary>
    public static int FindKind(long worldSeed, int chunkX, int chunkZ)
    {
        return Array.FindIndex(DenKind.All, kind =>
            MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, DenQuestion + kind.Rocks) % kind.OneInChunks == 0);
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        int kindNumber = FindKind(serverApi.WorldManager.Seed, request.ChunkX, request.ChunkZ);
        bool hasBlocks = chiselled != null && soil != null && bedding != null && wornEarth != null && stick != null && root != null && remains.Count > 0;
        if (forestWorld == null || !hasBlocks || kindNumber < 0)
        {
            return;
        }

        try
        {
            TryDig(forestWorld, DenKind.All[kindNumber], request.Chunks[0].MapChunk, request.ChunkX, request.ChunkZ);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Digging a den failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void TryDig(ForestWorld world, DenKind kind, IMapChunk mapChunk, int chunkX, int chunkZ)
    {
        if (serverApi.ModLoader.GetModSystem<GiantSiteModSystem>().IsReserved(mapChunk, chunkX, chunkZ))
        {
            return;
        }

        blockAccessor.BeginColumn();
        random.InitPositionSeed(chunkX, chunkZ);
        world.LoadNearbyStructures(chunkX, chunkZ, 0, ignoreGiants: true);
        int margin = kind.Reach + DistanceToChunkEdge;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            int middleX = chunkX * ForestWorld.ChunkSize + margin + random.NextInt(ForestWorld.ChunkSize - 2 * margin);
            int middleZ = chunkZ * ForestWorld.ChunkSize + margin + random.NextInt(ForestWorld.ChunkSize - 2 * margin);
            int[,]? grounds = ReadGround(world, kind, mapChunk, middleX, middleZ);
            if (grounds == null || !TryChooseMouth(kind, grounds, out int direction, out int floor))
            {
                continue;
            }

            int[,] natural = (int[,])grounds.Clone();
            for (int column = 0; column < natural.Length; column++)
            {
                natural[column / natural.GetLength(0), column % natural.GetLength(0)] -= floor;
            }

            DenShape? den = DenShape.Create(kind, GetAngle(direction), natural, random.NextFloat);
            BlockPos middle = new BlockPos(middleX, floor, middleZ, 0);
            Block? rock = FindRock(middle);
            if (den == null || (kind.Rocks > 0 && rock == null) || !CanDig(kind, den, grounds, middle))
            {
                continue;
            }

            Build(world, kind, den, grounds, middle, rock ?? soil!, mapChunk);
            SaveNotes(kind, middle, direction, mapChunk);
            Mod.Logger.Debug("Den placed ({0}). To see it: /tp ={1} {2} ={3}", kind.Name, middleX, grounds[kind.Reach, kind.Reach] + 3, middleZ);
            return;
        }
    }

    private static double GetAngle(int direction)
    {
        return direction * 2 * Math.PI / Directions;
    }

    // ------------------------------------------------------------------ Finding a place

    /// <summary>The ground heights of the whole square, with UnknownHeight where nothing may be dug. Null if
    /// the middle is no forest.</summary>
    private int[,]? ReadGround(ForestWorld world, DenKind kind, IMapChunk mapChunk, int middleX, int middleZ)
    {
        int middleGround = world.GetGroundHeight(middleX, middleZ);
        if (middleGround == ForestWorld.UnknownHeight || world.GetForestDensity(mapChunk, middleX, middleGround, middleZ) < LowestForestDensity)
        {
            return null;
        }

        int side = 2 * kind.Reach + 1;
        int[,] grounds = new int[side, side];
        for (int indexX = 0; indexX < side; indexX++)
        {
            for (int indexZ = 0; indexZ < side; indexZ++)
            {
                int x = middleX - kind.Reach + indexX;
                int z = middleZ - kind.Reach + indexZ;
                int ground = world.GetGroundHeight(x, z);
                bool isFree = ground != ForestWorld.UnknownHeight
                    && !world.HasFluid(x, ground + 1, z)
                    && world.HasSolidGround(x, ground, z)
                    && ForestWorld.IsPlainSoil(blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid))
                    && world.CanPlaceAt(new BlockPos(x, ground + 1, z, 0))
                    && world.IsFreeOfStructures(x, ground, z)
                    && world.Humans.GetLandUse(x, z) == HumanTraces.Wilderness;
                grounds[indexX, indexZ] = isFree ? ground : ForestWorld.UnknownHeight;
            }
        }

        return grounds;
    }

    /// <summary>Turns the opening downhill, so that the hollow goes into the slope behind it.</summary>
    private bool TryChooseMouth(DenKind kind, int[,] grounds, out int bestDirection, out int bestFloor)
    {
        bestDirection = -1;
        bestFloor = 0;
        double bestRise = double.MinValue;

        // The hollow must lie below the lowest ground above it.
        int radius = (int)Math.Ceiling(kind.RoomRadius);
        int lowestAbove = int.MaxValue;
        for (int x = -radius; x <= radius; x++)
        {
            for (int z = -radius; z <= radius; z++)
            {
                lowestAbove = Math.Min(lowestAbove, grounds[kind.Reach + x, kind.Reach + z]);
            }
        }

        if (lowestAbove == ForestWorld.UnknownHeight)
        {
            return false;
        }

        int firstDirection = random.NextInt(Directions);
        for (int number = 0; number < Directions; number++)
        {
            int direction = (firstDirection + number) % Directions;
            double angle = GetAngle(direction);
            int GetGround(double along)
            {
                return grounds[
                    kind.Reach + (int)Math.Round(along * Math.Cos(angle)),
                    kind.Reach + (int)Math.Round(along * Math.Sin(angle))];
            }

            // In a steep slope, the ground before the opening is lower than that. Then there is no trench.
            int groundBefore = GetGround(kind.Front + 1);
            int floor = Math.Min(lowestAbove - kind.Depth, groundBefore);
            double rise = lowestAbove - groundBefore;
            bool hasWayIn = groundBefore != ForestWorld.UnknownHeight && GetGround(kind.Front + 2) >= floor - LargestStepAtMouth;
            if (hasWayIn && rise > bestRise)
            {
                bestRise = rise;
                bestDirection = direction;
                bestFloor = floor;
            }
        }

        return bestDirection >= 0;
    }

    /// <summary>Only plain soil and rock can be dug, and only where there is no cave around the hollow.</summary>
    private bool CanDig(DenKind kind, DenShape den, int[,] grounds, BlockPos middle)
    {
        // One block more on each side than the den changes, because sand or gravel there would fall in.
        HashSet<(int X, int Z)> columns = new HashSet<(int X, int Z)>();
        int highest = 0;
        foreach (DenBlock block in den.Blocks)
        {
            highest = Math.Max(highest, block.Up);
            columns.Add((block.X, block.Z));
            columns.Add((block.X + 1, block.Z));
            columns.Add((block.X - 1, block.Z));
            columns.Add((block.X, block.Z + 1));
            columns.Add((block.X, block.Z - 1));
        }

        foreach ((int x, int z) in columns)
        {
            if (Math.Abs(x) > kind.Reach || Math.Abs(z) > kind.Reach)
            {
                continue;
            }

            int ground = grounds[x + kind.Reach, z + kind.Reach];
            if (ground == ForestWorld.UnknownHeight)
            {
                return false;
            }

            for (int y = middle.Y - 1; y <= Math.Min(ground, middle.Y + highest + 2); y++)
            {
                BlockPos position = new BlockPos(middle.X + x, y, middle.Z + z, 0);
                Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
                bool isRock = block.BlockMaterial == EnumBlockMaterial.Stone && block.FirstCodePart() == "rock";
                if (!ForestWorld.IsPlainSoil(block) && !isRock)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>The rock below the den, for its boulders.</summary>
    private Block? FindRock(BlockPos middle)
    {
        for (int depth = 1; depth <= 12; depth++)
        {
            Block block = blockAccessor.GetBlock(middle.DownCopy(depth), BlockLayersAccess.Solid);
            if (block.BlockMaterial == EnumBlockMaterial.Stone && block.FirstCodePart() == "rock")
            {
                return block;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------ Building

    private void Build(ForestWorld world, DenKind kind, DenShape den, int[,] grounds, BlockPos middle, Block rock, IMapChunk mapChunk)
    {
        for (int x = -kind.Reach; x <= kind.Reach; x++)
        {
            for (int z = -kind.Reach; z <= kind.Reach; z++)
            {
                int newGround = middle.Y + den.Surface[x + kind.Reach, z + kind.Reach];
                if (newGround != grounds[x + kind.Reach, z + kind.Reach])
                {
                    // The game's trees and plants read this map later.
                    int column = (middle.Z + z) % ForestWorld.ChunkSize * ForestWorld.ChunkSize + (middle.X + x) % ForestWorld.ChunkSize;
                    mapChunk.WorldGenTerrainHeightMap[column] = (ushort)newGround;
                }
            }
        }

        HashSet<(int X, int Up, int Z)> emptyPlaces = new HashSet<(int X, int Up, int Z)>();
        HashSet<(int X, int Z)> dugColumns = new HashSet<(int X, int Z)>();
        foreach (DenBlock part in den.Blocks)
        {
            BlockPos position = middle.AddCopy(part.X, part.Up + 1, part.Z);
            if (part.Up == 0)
            {
                dugColumns.Add((part.X, part.Z));
            }

            if (part.Boxes.Count == 0)
            {
                world.RemovePlant(position.X, position.Y + 1, position.Z);
                blockAccessor.SetBlock(0, position);
                emptyPlaces.Add((part.X, part.Up, part.Z));
            }
            else
            {
                int ground = grounds[part.X + kind.Reach, part.Z + kind.Reach];
                if (position.Y >= ground)
                {
                    world.RemovePlant(position.X, position.Y + 1, position.Z);
                }

                if (position.Y == ground + 1)
                {
                    // Dug earth or a boulder lies here now, so no grass grows below it.
                    BlockPos below = position.DownCopy();
                    Block oldGround = blockAccessor.GetBlock(below, BlockLayersAccess.Solid);
                    if (ForestWorld.IsPlainSoil(oldGround))
                    {
                        blockAccessor.SetBlock(GetGrassless(oldGround).Id, below);
                    }
                }

                // The way in and everything inside is bare earth.
                bool isFresh = position.Y < ground || den.IsBeforeMouth(part.X, part.Z);
                PlacePart(world, part, position, rock, isFresh ? 0.05f : 0.85f, isFresh ? 0.05f : 0.3f);
            }
        }

        LayFloor(world, den, dugColumns, middle, kind);
        PlaceRemains(kind, den, emptyPlaces, middle, rock);
    }

    private Block GetGrassless(Block soilBlock)
    {
        return serverApi.World.GetBlock(soilBlock.CodeWithVariant("grasscoverage", "none")) ?? soil!;
    }

    private void PlacePart(ForestWorld world, DenBlock part, BlockPos position, Block rock, float topMoss, float sideMoss)
    {
        // The earth is the soil or rock that is there now. Where there was only air, it is loose soil.
        Block oldBlock = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        Block earth = ForestWorld.IsPlainSoil(oldBlock) ? GetGrassless(oldBlock) : ForestWorld.IsGroundMaterial(oldBlock) ? oldBlock : soil!;
        Block GetMaterial(byte material) => material switch
        {
            DenShape.Rock => rock,
            DenShape.Bedding => bedding!,
            DenShape.Root => root!,
            _ => earth,
        };

        if (part.Boxes.Count == 1 && part.Boxes[0] == new CellBox(0, 0, 0, 16, 16, 16, part.Boxes[0].Material))
        {
            blockAccessor.SetBlock(GetMaterial(part.Boxes[0].Material).Id, position);
            return;
        }

        // List only the materials that this block really uses, the earth first.
        List<byte> used = part.Boxes.Select(box => box.Material).Distinct().Order().ToList();
        List<uint> boxes = part.Boxes.ConvertAll(box =>
            BlockEntityMicroBlock.ToUint(box.X1, box.Up1, box.Z1, box.X2, box.Up2, box.Z2, used.IndexOf(box.Material)));
        BlockEntityMicroBlock? dug = TreeRoot.PlaceChiselled(blockAccessor, chiselled!, position, used.Select(GetMaterial).ToArray(), boxes);
        if (dug != null)
        {
            dug.BlockName = BlockName;
            dug.DecorIds = world.ChooseMossForChiselledBlock(random, topMoss, sideMoss);
        }
    }

    /// <summary>Dry grass below the heap in the hollow, and earth without grass before the opening.</summary>
    private void LayFloor(ForestWorld world, DenShape den, HashSet<(int X, int Z)> dugColumns, BlockPos middle, DenKind kind)
    {
        for (int x = -kind.Reach; x <= kind.Reach; x++)
        {
            for (int z = -kind.Reach; z <= kind.Reach; z++)
            {
                bool isRoom = den.IsRoom(x, z);
                bool isDug = dugColumns.Contains((x, z));

                // The ground at the end of the trench is worn too, but not below dug earth and boulders.
                bool isOpenGround = den.IsBeforeMouth(x, z) && !den.Blocks.Exists(block => block.X == x && block.Z == z);
                if (!isRoom && !isDug && !isOpenGround)
                {
                    continue;
                }

                // Dug columns have the height of the floor, the others the height of their surface.
                int height = isRoom || isDug ? 0 : den.Surface[x + kind.Reach, z + kind.Reach];
                Block floor = soil!;
                if (den.HasBedding(x, z) || (isRoom && random.NextFloat() < ScatteredBeddingChance))
                {
                    floor = bedding!;
                }
                else if (random.NextFloat() < WornGroundChance)
                {
                    floor = wornEarth!;
                }
                else if (!isRoom && !isDug)
                {
                    continue;
                }

                blockAccessor.SetBlock(floor.Id, middle.AddCopy(x, height, z));
                if (isOpenGround)
                {
                    world.RemovePlant(middle.X + x, middle.Y + height + 1, middle.Z + z);
                }
            }
        }
    }

    /// <summary>Bones in the hollow, and some bones, sticks and loose stones before it.</summary>
    private void PlaceRemains(DenKind kind, DenShape den, HashSet<(int X, int Up, int Z)> emptyPlaces, BlockPos middle, Block rock)
    {
        // Null for rocks without loose stones, for example from other mods. Then there are only sticks.
        Block? stones = serverApi.World.GetBlock(new AssetLocation($"loosestones-{rock.Variant["rock"]}-free"));
        // Small animals only leave the last, tiny kind.
        int firstKind = kind == DenKind.Burrow ? remains.Count - 1 : 0;
        List<(int X, int Z)> inside = emptyPlaces.Where(place => place.Up == 0 && den.IsRoom(place.X, place.Z)).Select(place => (place.X, place.Z)).Order().ToList();
        int bonesInside = kind.Rocks == 0 ? random.NextInt(2) : kind.Rocks - 1 + random.NextInt(2);
        for (int number = 0; number < bonesInside && inside.Count > 0; number++)
        {
            int index = random.NextInt(inside.Count);
            (int x, int z) = inside[index];
            inside.RemoveAt(index);
            Place(remains[firstKind + random.NextInt(remains.Count - firstKind)], middle.AddCopy(x, 1, z));
        }

        List<(int X, int Z)> outside = new List<(int X, int Z)>();
        for (int x = -kind.Reach; x <= kind.Reach; x++)
        {
            for (int z = -kind.Reach; z <= kind.Reach; z++)
            {
                bool isOpen = den.IsBeforeMouth(x, z) && !den.Blocks.Exists(block => block.X == x && block.Z == z);
                if (isOpen)
                {
                    outside.Add((x, z));
                }
            }
        }

        // In turns a bone, a stick and loose stones. There are no bones before a burrow.
        int thingsOutside = 2 + 2 * kind.Rocks + random.NextInt(3);
        for (int number = 0; number < thingsOutside && outside.Count > 0; number++)
        {
            int index = random.NextInt(outside.Count);
            (int x, int z) = outside[index];
            outside.RemoveAt(index);
            bool isBone = kind.Rocks > 0 && number % 3 == 0;
            Block thing = isBone ? remains[random.NextInt(remains.Count)] : number % 3 == 2 && stones != null ? stones : stick!;
            Place(thing, middle.AddCopy(x, den.Surface[x + kind.Reach, z + kind.Reach] + 1, z));
        }
    }

    private void Place(Block block, BlockPos position)
    {
        Block oldBlock = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        Block below = blockAccessor.GetBlock(position.DownCopy(), BlockLayersAccess.Solid);
        bool isFree = oldBlock.Id == 0 || (oldBlock.BlockMaterial == EnumBlockMaterial.Plant && oldBlock.EntityClass == null);
        if (!isFree || !ForestWorld.HasFullTop(below))
        {
            return;
        }

        blockAccessor.SetBlock(block.Id, position);
        if (block.EntityClass != null)
        {
            blockAccessor.SpawnBlockEntity(block.EntityClass, position);
        }
    }

    /// <summary>Notes the den as a structure, so that trees, logs, ruins and giant things keep away.</summary>
    private static void SaveNotes(DenKind kind, BlockPos middle, int direction, IMapChunk mapChunk)
    {
        mapChunk.SetModdata(NoteKey, new[] { middle.X, middle.Y, middle.Z, direction, Array.IndexOf(DenKind.All, kind) });
        mapChunk.MapRegion.AddGeneratedStructure(new GeneratedStructure
        {
            Code = StructureCode,
            Group = StructureCode,
            Location = GetArea(kind, middle),
            SuppressTreesAndShrubs = true,
            SuppressRivulets = true,
        });
    }

    /// <summary>Everything that belongs to a den.</summary>
    /// <param name="middle">With the height of the floor.</param>
    public static Cuboidi GetArea(DenKind kind, BlockPos middle)
    {
        return new Cuboidi(
            middle.X - kind.Reach, middle.Y - 2, middle.Z - kind.Reach,
            middle.X + kind.Reach, middle.Y + 12, middle.Z + kind.Reach);
    }
}
