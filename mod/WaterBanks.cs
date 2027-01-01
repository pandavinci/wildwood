using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// Adds the plants and small things at all fresh water, inside and outside of forests: reeds, water lilies,
/// flowers, ferns, moss, mud, loose stones and sticks. The boulders and the wood are there already, see
/// WaterDressing. It adds no water. ForestFloorModSystem calls it at the end of its own step, so that nothing
/// else changes.
/// </summary>
public sealed class WaterBanks
{
    // Plants grow up to this far from the edge, on both sides. The middle of a lake stays open.
    private const int WidestBank = 3;

    // The ground may be this much higher or lower than the water, for each block away from it.
    private const int LargestStepToWater = 1;

    // Chances per column directly at the water. The rest stays as it is. The character of the water changes
    // most of them, see WaterCharacter.
    private const float MudChance = 0.08f;
    private const float MossChance = 0.35f;
    private const float StoneChance = 0.09f;
    private const float StickChance = 0.06f;
    private const float FernChance = 0.12f;
    private const float FlowerChance = 0.13f;

    // One and two columns further out there is less of all.
    private const float AmountFurtherOut = 0.5f;

    // Reeds stand in groups: only where the noise is above this value. A reedy pond has more groups.
    private const double ReedThreshold = 0.6;
    private const double ReedThresholdStep = 0.12;
    private const float ReedChance = 0.45f;

    // Lilies lie in groups too, and there are a few single ones.
    private const double LilyThreshold = 0.5;
    private const float LilyChance = 0.28f;
    private const float SingleLilyChance = 0.04f;

    // Stones on the bottom, where the water is shallow enough to see them.
    private const float StoneInWaterChance = 0.09f;
    private const int DeepestStone = 3;

    // Drier or colder land has only stones and sticks.
    private const float LowestRainfallForPlants = 0.3f;
    private const float ColdestForPlants = -5f;

    // The climate of these plants in the base game (worldgen/blockpatches).
    private const float ColdestForReeds = 3f;
    private const float WarmestForReeds = 23f;
    private const float LowestRainfallForReeds = 0.4f;

    // The game itself starts at 10. But water lilies also grow in cool countries.
    private const float ColdestForLilies = 4f;
    private const float LowestRainfallForLilies = 0.5f;

    private readonly ICoreServerAPI serverApi;
    private readonly IWorldGenBlockAccessor blockAccessor;
    private readonly ForestWorld world;
    private readonly Action<int, int, Block?> placePlant;
    private readonly LCGRandom random;
    private readonly System.Func<int, int, Block?> chooseFlower;
    private readonly NormalizedSimplexNoise reedNoise;
    private readonly NormalizedSimplexNoise lilyNoise;

    private readonly Block? mud;
    private readonly Block? stick;
    private readonly Block? fern;
    private readonly Block? reeds;
    private readonly Block? reedsInWater;
    private readonly Block? lily;

    /// <param name="placePlant">Places a block on the ground of a column, if the place is free.</param>
    /// <param name="chooseFlower">Gives a flower for this place, or null.</param>
    public WaterBanks(
        ICoreServerAPI serverApi,
        IWorldGenBlockAccessor blockAccessor,
        ForestWorld world,
        Action<int, int, Block?> placePlant,
        System.Func<int, int, Block?> chooseFlower)
    {
        this.serverApi = serverApi;
        this.blockAccessor = blockAccessor;
        this.world = world;
        this.placePlant = placePlant;
        this.chooseFlower = chooseFlower;
        long seed = serverApi.WorldManager.Seed;
        random = new LCGRandom(seed + 58003);
        reedNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / 14.0, 0.5, seed + 58004);
        lilyNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / 9.0, 0.5, seed + 58006);
        mud = world.FindBlock("muddygravel");
        stick = world.FindBlock("loosestick-free");
        fern = world.FindBlock("fern-deerfern");
        reeds = world.FindBlock("tallplant-coopersreed-land-normal-free");
        reedsInWater = world.FindBlock("tallplant-coopersreed-water-normal-free");
        lily = world.FindBlock("waterlily");
    }

    /// <summary>Decorates one chunk. The structures near it must be loaded already.</summary>
    public void Decorate(IMapChunk mapChunk, int startX, int startZ)
    {
        // The border around the chunk shows water that lies in the neighbour chunks.
        const int size = ForestWorld.ChunkSize;
        int[,] waterHeights = new int[size + 2 * WidestBank, size + 2 * WidestBank];
        bool hasWater = false;
        for (int x = 0; x < size + 2 * WidestBank; x++)
        {
            for (int z = 0; z < size + 2 * WidestBank; z++)
            {
                waterHeights[x, z] = GetWaterHeight(startX + x - WidestBank, startZ + z - WidestBank);
                hasWater |= waterHeights[x, z] > 0;
            }
        }

        if (!hasWater)
        {
            return;
        }

        random.InitPositionSeed(startX / size, startZ / size);
        int middle = size / 2;
        int height = Math.Max(world.GetMapHeight(startX + middle, startZ + middle), 1);
        Place place = new Place(mapChunk, world.GetClimate(mapChunk, startX + middle, height, startZ + middle));
        System.Func<int, int, WaterCharacter> getCharacter = WaterDressing.LoadCharacters(
            blockAccessor, serverApi.WorldManager.Seed, startX, startZ, WidestBank);
        for (int x = 0; x < size; x++)
        {
            for (int z = 0; z < size; z++)
            {
                int ownWater = waterHeights[x + WidestBank, z + WidestBank];
                (int distance, int otherWater) = FindEdge(waterHeights, x + WidestBank, z + WidestBank);
                if (distance > WidestBank)
                {
                    continue;
                }

                WaterCharacter character = getCharacter(startX + x, startZ + z);
                if (ownWater > 0)
                {
                    DecorateWater(place, character, startX + x, ownWater, startZ + z, distance);
                }
                else
                {
                    DecorateBank(place, character, startX + x, otherWater, startZ + z, distance);
                }
            }
        }
    }

    /// <summary>The chunk, and the climate in its middle.</summary>
    private readonly record struct Place(IMapChunk MapChunk, (float Temperature, float Rainfall) Climate)
    {
        public bool HasPlants => Climate.Temperature >= ColdestForPlants && Climate.Rainfall >= LowestRainfallForPlants;
    }

    /// <summary>How far it is from water to land or from land to water, straight in one of the 4 directions.</summary>
    /// <returns>The distance, and the height of the water there. More than WidestBank if there is no edge.</returns>
    private static (int Distance, int Water) FindEdge(int[,] waterHeights, int indexX, int indexZ)
    {
        bool isWet = waterHeights[indexX, indexZ] > 0;
        for (int distance = 1; distance <= WidestBank; distance++)
        {
            foreach ((int stepX, int stepZ) in WaterBody.Sides)
            {
                int water = waterHeights[indexX + distance * stepX, indexZ + distance * stepZ];
                if (water > 0 != isWet)
                {
                    return (distance, water);
                }
            }
        }

        return (WidestBank + 1, 0);
    }

    /// <summary>
    /// Puts a water plant into a column of a magical place: a lily on still water, or reeds on the ground beside
    /// it. The caller has decided already that a plant is wanted.
    /// </summary>
    /// <returns>False if the column is neither water nor beside it.</returns>
    public bool TryPlaceWaterPlant(IMapChunk mapChunk, int x, int z)
    {
        int water = GetWaterHeight(x, z);
        if (water > 0)
        {
            random.InitPositionSeed(x, z);
            TryPlaceLily(mapChunk, x, water, z, chance: 1f);
            return true;
        }

        if (!Array.Exists(WaterBody.Sides, side => GetWaterHeight(x + side.X, z + side.Z) > 0))
        {
            return false;
        }

        (float temperature, float rainfall) = world.GetClimate(mapChunk, x, world.GetMapHeight(x, z), z);
        if (IsReedClimate(temperature, rainfall))
        {
            placePlant(x, z, reeds);
        }

        return true;
    }

    private static bool IsReedClimate(float temperature, float rainfall)
    {
        return temperature is >= ColdestForReeds and <= WarmestForReeds && rainfall >= LowestRainfallForReeds;
    }

    /// <summary>The height of the top water block of a column, or 0 without fresh water.</summary>
    private int GetWaterHeight(int x, int z)
    {
        int ground = world.GetMapHeight(x, z);
        if (ground == ForestWorld.UnknownHeight || !world.HasFluid(x, ground + 1, z))
        {
            return 0;
        }

        int height = ground + 1;
        while (world.HasFluid(x, height + 1, z))
        {
            height++;
        }

        Block fluid = blockAccessor.GetBlock(new BlockPos(x, height, z, 0), BlockLayersAccess.Fluid);
        return fluid.LiquidCode == "water" ? height : 0;
    }

    /// <summary>Lilies, reeds in shallow water, and stones on the bottom.</summary>
    private void DecorateWater(Place place, WaterCharacter character, int x, int water, int z, int distance)
    {
        float reedChoice = random.NextFloat();
        float stoneChoice = random.NextFloat();
        int ground = world.GetMapHeight(x, z);
        BlockPos bottom = new BlockPos(x, ground + 1, z, 0);
        bool isShallow = ground == water - 1;
        bool wantsReeds = isShallow
            && distance == 1
            && HasReeds(place, character, x, z)
            && reedChoice < ReedChance;
        bool wantsStones = water - ground <= DeepestStone && stoneChoice < StoneInWaterChance * character.Stones;
        Block? block = wantsReeds ? reedsInWater : wantsStones ? FindLooseStones(place.MapChunk, x, z, "water") : null;
        bool isFree = block != null
            && blockAccessor.GetBlock(bottom, BlockLayersAccess.Solid).Id == 0
            && blockAccessor.GetBlock(bottom.UpCopy(), BlockLayersAccess.Solid).Id == 0
            && ForestWorld.IsGroundMaterial(blockAccessor.GetBlock(bottom.DownCopy(), BlockLayersAccess.Solid))
            && world.IsStillWater(x, water, z)
            && IsWild(x, water, z);
        if (isFree)
        {
            // Only this layer, so that the water stays.
            blockAccessor.SetBlock(block!.Id, bottom, BlockLayersAccess.Solid);
            if (wantsReeds)
            {
                return;
            }
        }

        float lilyChance = lilyNoise.Noise(x, z) > LilyThreshold ? LilyChance : SingleLilyChance;
        TryPlaceLily(place.MapChunk, x, water, z, lilyChance * (float)character.Lilies);
    }

    private bool HasReeds(Place place, WaterCharacter character, int x, int z)
    {
        return IsReedClimate(place.Climate.Temperature, place.Climate.Rainfall)
            && reedNoise.Noise(x, z) > ReedThreshold + ReedThresholdStep * (1 - character.Reeds);
    }

    private void TryPlaceLily(IMapChunk mapChunk, int x, int water, int z, float chance)
    {
        if (random.NextFloat() >= chance)
        {
            return;
        }

        (float temperature, float rainfall) = world.GetClimate(mapChunk, x, water, z);
        bool isWanted = temperature >= ColdestForLilies && rainfall >= LowestRainfallForLilies;
        Block fluid = blockAccessor.GetBlock(new BlockPos(x, water, z, 0), BlockLayersAccess.Fluid);
        bool isCalm = fluid.Code.Path.StartsWith("water-still", StringComparison.Ordinal);
        BlockPos position = new BlockPos(x, water + 1, z, 0);
        if (isWanted && isCalm && lily != null && blockAccessor.GetBlock(position).Id == 0 && IsWild(x, water, z))
        {
            lily.TryPlaceBlockForWorldGen(blockAccessor, position, BlockFacing.UP, random);
        }
    }

    /// <summary>Not in cities and fields, and not at buildings or bridges.</summary>
    private bool IsWild(int x, int y, int z)
    {
        return world.Humans.GetLandUse(x, z) == HumanTraces.Wilderness
            && !world.Humans.IsNearBridge(x, z)
            && world.IsFreeOfStructures(x, y, z);
    }

    private void DecorateBank(Place place, WaterCharacter character, int x, int water, int z, int distance)
    {
        int ground = world.GetGroundHeight(x, z);
        if (ground == ForestWorld.UnknownHeight || Math.Abs(ground - water) > LargestStepToWater * distance)
        {
            return;
        }

        // Only natural ground, so that a bank that people built stays as it is.
        BlockPos position = new BlockPos(x, ground, z, 0);
        Block surface = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        bool isSoil = ForestWorld.IsPlainSoil(surface) || surface.FirstCodePart() == "forestfloor";
        bool isNatural = isSoil || surface.BlockMaterial is EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel;
        if (!isNatural || surface.EntityClass != null || !ForestWorld.HasFullTop(surface) || !IsWild(x, ground, z))
        {
            return;
        }

        float choice = random.NextFloat();
        bool wantsMoss = random.NextFloat() < MossChance;
        float reedChoice = random.NextFloat();
        bool isAtWater = distance == 1;
        BlockPos above = position.UpCopy();
        bool isOpen = blockAccessor.GetBlock(above, BlockLayersAccess.Solid).Id == 0;
        if (isAtWater && reedChoice < ReedChance && HasReeds(place, character, x, z))
        {
            placePlant(x, z, reeds);
            return;
        }

        bool canBeMud = isAtWater && isSoil && place.HasPlants;
        if (canBeMud && choice < MudChance)
        {
            // Nothing may stand on it, and gravel needs firm ground below it.
            if (isOpen && mud != null && world.HasSolidGround(x, ground, z))
            {
                blockAccessor.SetBlock(mud.Id, position);
            }

            return;
        }

        // Subtract one chance after the other, so that each thing gets its own part of the numbers from 0 to 1.
        float amount = isAtWater ? 1 : AmountFurtherOut;
        choice = (choice - MudChance) / amount;
        float stones = StoneChance * (float)character.Stones;
        float sticks = StickChance * (float)character.Wood;
        float flowers = FlowerChance * (float)character.Flowers;
        if (choice < 0)
        {
            return;
        }

        if (choice < stones + sticks)
        {
            Block? loose = choice < stones ? FindLooseStones(place.MapChunk, x, z, "free") : stick;
            bool isFree = isOpen || blockAccessor.GetBlock(above, BlockLayersAccess.Solid).FirstCodePart() == "tallgrass";
            if (loose != null && isFree && !world.HasFluid(x, ground + 1, z) && world.CanPlaceAt(above.UpCopy()))
            {
                blockAccessor.SetBlock(loose.Id, above);
            }
        }
        else if (place.HasPlants && choice < stones + sticks + flowers)
        {
            placePlant(x, z, chooseFlower(x, z));
        }
        else if (place.HasPlants && choice < stones + sticks + flowers + FernChance)
        {
            placePlant(x, z, fern);
        }

        if (wantsMoss && isAtWater && isSoil && isOpen && ForestWorld.IsForestClimate(place.Climate.Temperature, place.Climate.Rainfall))
        {
            world.AddMoss(position, random, amount: 0.8f);
        }
    }

    /// <param name="cover">"free" on land, "water" below the water.</param>
    private Block? FindLooseStones(IMapChunk mapChunk, int x, int z, string cover)
    {
        int column = z % ForestWorld.ChunkSize * ForestWorld.ChunkSize + x % ForestWorld.ChunkSize;
        string? rock = serverApi.World.GetBlock(mapChunk.TopRockIdMap[column])?.Variant["rock"];
        return rock == null ? null : serverApi.World.GetBlock(new AssetLocation($"loosestones-{rock}-{cover}"));
    }
}
