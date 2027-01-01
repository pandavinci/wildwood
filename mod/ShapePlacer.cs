using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>How the blocks of a sculpture look and what the game calls them.</summary>
/// <param name="Name">The name of the chiselled blocks. Saved with the world.</param>
/// <param name="GetMaterial">The block for each material number of the sculpture.</param>
/// <param name="TopMoss">Chance for moss on the surfaces that point up, from 0 to 1.</param>
/// <param name="SideMoss">The same for the sides.</param>
public sealed record ShapeLook(string Name, System.Func<byte, Block> GetMaterial, float TopMoss, float SideMoss)
{
    /// <summary>The name of the small boulders. Saved with the world, and the search for monoliths leaves them out by it.</summary>
    public const string BoulderName = "Mossy boulder\nLeft here by the ice";

    /// <summary>The block for each material number where a whole block is full. Null if GetMaterial fits there too.</summary>
    public System.Func<byte, Block>? GetFullBlock { get; init; }

    public static ShapeLook ForBoulder(Block rock, double mossShare)
    {
        return new ShapeLook(BoulderName, _ => rock, (float)(0.8 * mossShare), (float)(0.35 * mossShare));
    }

    /// <summary>The wood of an ancient tree: birch in the cold north, and oak everywhere else.</summary>
    public static string GetTreeWood(float temperature)
    {
        return temperature < 2f ? "birch" : "oak";
    }

    /// <summary>
    /// The living wood of ancient trees and roots. A cut log shows bright wood, but quartered logs have bark on
    /// their cut sides too. So the chiselled blocks are made of those. Their wood still says which log they give.
    /// </summary>
    /// <param name="bark">The wood with bark, for example "oak".</param>
    /// <returns>Null if the game has no such wood.</returns>
    public static ShapeLook? ForAncientWood(IWorldAccessor game, string name, string bark, float topMoss, float sideMoss)
    {
        ShapeLook? logs = ForWood(game, name, bark, topMoss, sideMoss);
        Block? Find(string direction) => game.GetBlock(new AssetLocation($"logquad-placed-{bark}-{direction}"));
        (Block? upright, Block? northSouth, Block? westEast) = (Find("ud"), Find("ns"), Find("we"));
        if (logs == null || upright == null || northSouth == null || westEast == null)
        {
            return logs;
        }

        return logs with
        {
            GetFullBlock = logs.GetMaterial,
            GetMaterial = material => material switch
            {
                WoodShape.Upright => upright,
                WoodShape.NorthSouth => northSouth,
                WoodShape.WestEast => westEast,
                _ => logs.GetMaterial(material),
            },
        };
    }

    /// <summary>Wood with the materials of WoodShape.</summary>
    /// <param name="bark">The wood with bark, for example "oak".</param>
    /// <returns>Null if the game has no such wood.</returns>
    public static ShapeLook? ForWood(IWorldAccessor game, string name, string bark, float topMoss, float sideMoss)
    {
        Block? Find(string code) => game.GetBlock(new AssetLocation(code));
        Block? upright = Find($"log-placed-{bark}-ud");
        if (upright == null)
        {
            return null;
        }

        Block bare = Find("debarkedlog-aged-ud") ?? upright;
        Block inside = Find("debarkedlog-veryaged-ud") ?? bare;
        Dictionary<byte, Block> materials = new Dictionary<byte, Block>
        {
            [WoodShape.Upright] = upright,
            [WoodShape.NorthSouth] = Find($"log-placed-{bark}-ns") ?? upright,
            [WoodShape.WestEast] = Find($"log-placed-{bark}-we") ?? upright,
            [WoodShape.Bare] = bare,
            [WoodShape.Inside] = inside,
            [WoodShape.Rotten] = Find("debarkedlog-rotten-ud") ?? inside,
        };
        return new ShapeLook(name, material => materials[material], topMoss, sideMoss);
    }

    /// <summary>
    /// Old wood without bark. Logs with bark show bright wood wherever they are cut. This wood is equally dark on
    /// the outside, inside and at its ends, and what is rotten is a little darker still.
    /// </summary>
    /// <param name="lying">The direction of the grain, see WoodShape.GetLying.</param>
    /// <returns>Null if the game has no such wood.</returns>
    public static ShapeLook? ForHollowTrunk(IWorldAccessor game, byte lying, float topMoss, float sideMoss)
    {
        Block? Find(string code) => game.GetBlock(new AssetLocation(code));
        string direction = lying == WoodShape.WestEast ? "we" : "ns";
        Block? outside = Find("debarkedlog-veryaged-" + direction);
        if (outside == null)
        {
            return null;
        }

        Block inside = Find("debarkedlog-rotten-" + direction) ?? outside;
        Block rotten = Find("debarkedlog-veryrotten-" + direction) ?? inside;
        Block crumbs = Find("soil-compost-none") ?? rotten;
        return new ShapeLook(
            TreeRoot.HollowTrunkName,
            material => material switch
            {
                HollowTrunkFloor.Crumbs => crumbs,
                WoodShape.Rotten => rotten,
                WoodShape.Bare or WoodShape.Inside => inside,
                _ => outside,
            },
            topMoss,
            sideMoss);
    }
}

/// <summary>Places sculptures into the world, on land and in water.</summary>
public sealed class ShapePlacer
{
    private readonly IBlockAccessor blockAccessor;
    private readonly ForestWorld world;
    private readonly Block chiselled;

    public ShapePlacer(IBlockAccessor blockAccessor, ForestWorld world, Block chiselled)
    {
        this.blockAccessor = blockAccessor;
        this.world = world;
        this.chiselled = chiselled;
    }

    /// <summary>True if only air, water, plants or leaves are here.</summary>
    public bool IsFree(int x, int y, int z)
    {
        Block block = blockAccessor.GetBlock(new BlockPos(x, y, z, 0), BlockLayersAccess.Solid);
        bool isPlant = block.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves || block.Replaceable >= 6000;
        return block.Id == 0 || (isPlant && block.EntityClass == null);
    }

    /// <summary>Places all blocks that find a free place.</summary>
    /// <returns>How many were placed.</returns>
    public int Place(List<ShapeBlock> shape, ShapeLook look, LCGRandom random)
    {
        int placed = 0;
        foreach (ShapeBlock block in shape)
        {
            if (IsFree(block.X, block.Y, block.Z))
            {
                PlaceBlock(block, look, random);
                placed++;
            }
        }

        return placed;
    }

    /// <summary>Hangs up the leaves of a tree, where there is air. They are "placed" leaves, so they never wither.</summary>
    public void PlaceLeaves(AncientTree tree, string wood)
    {
        Block? leaves = world.FindBlock("leaves-placed-" + wood);
        Block? branchy = world.FindBlock("leavesbranchy-placed-" + wood);
        foreach (LeafBlock leaf in tree.Leaves)
        {
            BlockPos position = new BlockPos(leaf.X, leaf.Y, leaf.Z, 0);
            Block? block = leaf.IsBranchy ? branchy : leaves;
            if (block != null && blockAccessor.GetBlock(position).Id == 0)
            {
                blockAccessor.SetBlock(block.Id, position);
            }
        }
    }

    /// <summary>
    /// Packs each box into one number, which is how the game stores chiselled blocks. The number of
    /// the material in it counts through the returned list, which only has the materials in use.
    /// </summary>
    public static (Block[] Materials, List<uint> Boxes) Pack(IEnumerable<CellBox> boxes, System.Func<byte, Block> getMaterial)
    {
        List<Block> materials = new List<Block>();
        List<uint> packedBoxes = new List<uint>();
        foreach (CellBox box in boxes)
        {
            Block material = getMaterial(box.Material);
            if (!materials.Contains(material))
            {
                materials.Add(material);
            }

            packedBoxes.Add(BlockEntityMicroBlock.ToUint(box.X1, box.Up1, box.Z1, box.X2, box.Up2, box.Z2, materials.IndexOf(material)));
        }

        return (materials.ToArray(), packedBoxes);
    }

    private void PlaceBlock(ShapeBlock block, ShapeLook look, LCGRandom random)
    {
        BlockPos position = new BlockPos(block.X, block.Y, block.Z, 0);
        Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
        BlockEntityMicroBlock? part = null;
        // The wood of a hollow trunk has no normal log, so its full blocks need the saved name too to give one.
        if (block.IsFull && look.Name != TreeRoot.HollowTrunkName)
        {
            blockAccessor.SetBlock((look.GetFullBlock ?? look.GetMaterial)(block.Boxes[0].Material).Id, position);
        }
        else
        {
            (Block[] materials, List<uint> boxes) = Pack(block.Boxes, look.GetMaterial);
            part = TreeRoot.PlaceChiselled(blockAccessor, chiselled, position, materials, boxes);
            if (part != null)
            {
                part.BlockName = look.Name;
            }
        }

        world.RemovePlant(position.X, position.Y + 1, position.Z);
        world.RemovePlantBelow(position);
        if (fluid.Id != 0)
        {
            // The water stays in the same place as the wood or rock. Otherwise there would be a hole in it.
            blockAccessor.SetBlock(fluid.Id, position, BlockLayersAccess.Fluid);
        }
        else if (part != null)
        {
            part.DecorIds = world.ChooseMossForChiselledBlock(random, look.TopMoss, look.SideMoss);
        }
        else
        {
            world.AddMoss(position, random, look.SideMoss);
        }
    }
}
