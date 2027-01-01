using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>Digs a planned pond and fills it with still water, or with ice where it is very cold.</summary>
public sealed class PondDigger
{
    // The game's own ponds are ice below this yearly average.
    private const float ColdestForWater = -5f;
    private const float MuddyBottomChance = 0.6f;
    private const int DeepestMud = 3;

    private readonly IWorldGenBlockAccessor blockAccessor;
    private readonly ForestWorld world;
    private readonly Block? water;
    private readonly Block? ice;
    private readonly Block? soil;
    private readonly Block? mud;

    /// <summary>False if a block is missing. Then nothing may be dug.</summary>
    public bool IsReady => water != null && ice != null && soil != null && mud != null;

    public PondDigger(IWorldGenBlockAccessor blockAccessor, ForestWorld world)
    {
        this.blockAccessor = blockAccessor;
        this.world = world;
        water = world.FindBlock("water-still-7");
        ice = world.FindBlock("lakeice");
        soil = world.FindBlock("soil-medium-none");
        mud = world.FindBlock("muddygravel");
    }

    /// <summary>The height of the ground, or a negative number where no pond may be.</summary>
    public int GetGround(int x, int z)
    {
        int ground = world.GetGroundHeight(x, z);
        if (ground == ForestWorld.UnknownHeight)
        {
            return ForestWorld.UnknownHeight;
        }

        Block surface = blockAccessor.GetBlock(new BlockPos(x, ground, z, 0), BlockLayersAccess.Solid);
        bool isFree = ForestWorld.IsPlainSoil(surface)
            && world.CanPlaceAt(new BlockPos(x, ground + 1, z, 0))
            && world.IsFreeOfStructures(x, ground, z)
            && world.Humans.GetLandUse(x, z) == HumanTraces.Wilderness;
        return isFree ? ground : ForestWorld.UnknownHeight;
    }

    public bool IsSolid(int x, int y, int z)
    {
        BlockPos position = new BlockPos(x, y, z, 0);
        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        return (ForestWorld.IsGroundMaterial(block) || block.BlockMaterial == EnumBlockMaterial.Ore)
            && ForestWorld.HasFullTop(block)
            && blockAccessor.GetBlock(position, BlockLayersAccess.Fluid).Id == 0;
    }

    /// <param name="mapChunk">The chunk of the middle, for the climate.</param>
    public void Dig(IMapChunk mapChunk, PondShape pond, int middleX, int middleZ, LCGRandom random)
    {
        float temperature = world.GetClimate(mapChunk, middleX, pond.Water, middleZ).Temperature;
        Block fluid = temperature < ColdestForWater ? ice! : water!;
        foreach (((int x, int z), int bottom) in pond.Bottoms)
        {
            // Two more blocks, because a tall plant has two halves.
            int ground = world.GetGroundHeight(x, z);
            for (int y = Math.Max(ground, pond.Water) + 2; y > bottom; y--)
            {
                BlockPos position = new BlockPos(x, y, z, 0);
                blockAccessor.SetBlock(0, position);
                if (y <= pond.Water)
                {
                    blockAccessor.SetBlock(fluid.Id, position, BlockLayersAccess.Fluid);
                }
            }

            // Below deep water, the natural rock stays.
            Block bed = random.NextFloat() < MuddyBottomChance ? mud! : soil!;
            if (pond.Water - bottom <= DeepestMud)
            {
                blockAccessor.SetBlock(bed.Id, new BlockPos(x, bottom, z, 0));
            }

            // One map of the game has the ground below the water, the other one the water itself.
            IMapChunk? columnChunk = blockAccessor.GetMapChunk(x / ForestWorld.ChunkSize, z / ForestWorld.ChunkSize);
            if (columnChunk != null)
            {
                int column = z % ForestWorld.ChunkSize * ForestWorld.ChunkSize + x % ForestWorld.ChunkSize;
                columnChunk.WorldGenTerrainHeightMap[column] = (ushort)bottom;
                columnChunk.RainHeightMap[column] = (ushort)pond.Water;
            }
        }
    }
}
