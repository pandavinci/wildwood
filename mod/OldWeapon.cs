using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// An old sword or axe at the bottom of a deep pond. It leans against the rock, stored on the ground as if a
/// player had put it there. So it is part of the world, and never vanishes like a dropped item.
/// </summary>
public static class OldWeapon
{
    private const string StorageCode = "groundstorage";

    // Weapons of the game. The "ruined" ones are corroded finds that hold only a few hits.
    private static readonly string[] Codes =
    {
        "blade-falx-copper", "blade-falx-tinbronze", "blade-falx-blackbronze", "blade-falx-iron", "axe-felling-tinbronze", "axe-felling-iron",
        "blade-arming-ruined", "blade-claymore-ruined", "axe-bearded-ruined", "axe-double-ruined",
    };

    /// <summary>Places a weapon on one of the deepest columns.</summary>
    /// <returns>The name of the weapon, or null if there was no place.</returns>
    public static string? TryPlace(IWorldAccessor game, IBlockAccessor blockAccessor, PondShape pond, Block rock, Random random)
    {
        Block? storage = game.GetBlock(new AssetLocation(StorageCode));
        Item? weapon = game.GetItem(new AssetLocation(Codes[random.Next(Codes.Length)]));
        if (storage == null || weapon == null)
        {
            game.Logger.Warning("[wildwood] The old weapon for a deep pond does not exist in this version of the game. It is left out.");
            return null;
        }

        // The deepest columns first. The coordinates are only there to keep the order the same.
        List<(int X, int Z)> columns = pond.Bottoms.Keys.OrderBy(column => pond.Bottoms[column]).ThenBy(column => column).ToList();
        foreach ((int x, int z) in columns.Take(columns.Count / 3))
        {
            BlockPos place = new BlockPos(x, pond.Bottoms[(x, z)] + 1, z, 0);
            if (blockAccessor.GetBlock(place, BlockLayersAccess.Solid).Id != 0 || !IsFullRock(blockAccessor, place.DownCopy()))
            {
                continue;
            }

            BlockFacing? wall = BlockFacing.HORIZONTALS.FirstOrDefault(face => IsWall(blockAccessor, place.AddCopy(face)));
            if (wall != null && Place(blockAccessor, storage, weapon, place, wall, random))
            {
                return weapon.Code.Path;
            }
        }

        // A wide, level bottom. So put a rock beside the weapon.
        (int middleX, int middleZ) = columns[0];
        BlockPos middle = new BlockPos(middleX, pond.Bottoms[columns[0]] + 1, middleZ, 0);
        BlockFacing? side = BlockFacing.HORIZONTALS.FirstOrDefault(face =>
            pond.Bottoms.TryGetValue((middleX + face.Normali.X, middleZ + face.Normali.Z), out int bottom) && bottom + 1 == middle.Y);
        if (side == null || blockAccessor.GetBlock(middle, BlockLayersAccess.Solid).Id != 0)
        {
            return null;
        }

        for (int up = 0; up < 2; up++)
        {
            SetInWater(blockAccessor, rock, middle.AddCopy(side).Up(up));
        }

        return Place(blockAccessor, storage, weapon, middle, side, random) ? weapon.Code.Path : null;
    }

    /// <summary>The weapon at this position, or null.</summary>
    public static ItemStack? Find(IBlockAccessor blockAccessor, BlockPos position)
    {
        return (blockAccessor.GetBlockEntity(position) as BlockEntityGroundStorage)?.Inventory?.FirstNonEmptySlot?.Itemstack;
    }

    private static bool Place(IBlockAccessor blockAccessor, Block storage, Item weapon, BlockPos position, BlockFacing wall, Random random)
    {
        SetInWater(blockAccessor, storage, position);
        blockAccessor.SpawnBlockEntity(storage.EntityClass, position);
        if (blockAccessor.GetBlockEntity(position) is not BlockEntityGroundStorage ground)
        {
            // Without its data, the block would be empty and invisible. So take it away again.
            blockAccessor.SetBlock(0, position, BlockLayersAccess.Solid);
            return false;
        }

        ItemStack stack = new ItemStack(weapon);
        int newDurability = weapon.GetMaxDurability(stack);
        stack.Attributes.SetInt("durability", Math.Max(1, (int)(newDurability * (0.25 + 0.35 * random.NextDouble()))));
        ground.Inventory[0].Itemstack = stack;

        // The same as when a player leans it against this wall.
        ground.AttachFace = wall;
        ground.MeshAngle = (float)Math.Atan2(wall.Normali.X, wall.Normali.Z);
        return true;
    }

    /// <summary>Sets a block and keeps the water around it.</summary>
    private static void SetInWater(IBlockAccessor blockAccessor, Block block, BlockPos position)
    {
        Block fluid = blockAccessor.GetBlock(position, BlockLayersAccess.Fluid);
        blockAccessor.SetBlock(block.Id, position);
        blockAccessor.SetBlock(fluid.Id, position, BlockLayersAccess.Fluid);
    }

    /// <summary>True if there is rock at the foot and one block higher, because long weapons lean on the upper one.</summary>
    private static bool IsWall(IBlockAccessor blockAccessor, BlockPos position)
    {
        return IsFullRock(blockAccessor, position) && IsFullRock(blockAccessor, position.UpCopy());
    }

    // Not on sand or gravel. They could slide away, and the weapon would fall off.
    private static bool IsFullRock(IBlockAccessor blockAccessor, BlockPos position)
    {
        Block block = blockAccessor.GetBlock(position, BlockLayersAccess.Solid);
        return block.BlockMaterial is EnumBlockMaterial.Stone or EnumBlockMaterial.Ore or EnumBlockMaterial.Soil
            && block.EntityClass == null
            && ForestWorld.HasFullTop(block);
    }
}
