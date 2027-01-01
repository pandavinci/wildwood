using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Everything about the chiselled blocks that serve as tree roots: placing them, recognizing them
/// again, and giving a whole log when a player breaks one. Wildwood's chiselled rocks give loose stones.
/// </summary>
public static class TreeRoot
{
    // This text is saved with each root of Wildwood. The game shows the first line as the name of the
    // block and the second line below it. It is also how these roots are recognized. A player could
    // give a chiselled block the same text, but gains nothing: the block needs a log inside to give
    // a log, and putting a log inside costs a log.
    public const string RootName = "Tree root\nGrown by nature, not made with a chisel";

    /// <summary>The same for the thin branches in water. They give a stick.</summary>
    public const string BranchName = "Sunken branch\nThe water has washed it bare";

    /// <summary>
    /// The same for the chiselled blocks of a giant stump. They give a log too, but one stroke of an
    /// axe must never cut down the whole stump. So they have their own name. Saved with the world.
    /// </summary>
    public const string GiantStumpName = "Giant tree stump\nHollow for hundreds of years";

    // The other large things of wood. They work like the giant stump: one stroke, one block, one log.
    public const string AncientTreeName = "Ancient tree\nIt was old when the stones were raised";
    public const string AncientRootName = "Ancient root\nIt holds the stone";
    public const string HollowTrunkName = "Fallen hollow trunk\nThe forest takes it back";

    private const int CubesInBlock = 16 * 16 * 16;

    // A piece of rock of at least 1/16 of a block always gives a stone.
    private const int FewestCubesForStone = CubesInBlock / 16;

    private const string HarmonyId = "wildwood.treeroot";
    private static Harmony? harmony;

    // The game keeps the sides that make their surroundings darker in this protected field. Its
    // default is "all sides", which suits full blocks but would put dark shadows around thin roots.
    private static readonly AccessTools.FieldRef<BlockEntityMicroBlock, int> DarkSides =
        AccessTools.FieldRefAccess<BlockEntityMicroBlock, int>("emitSideAo");

    /// <summary>Places a chiselled root.</summary>
    /// <param name="materials">The blocks it is made of. The number of the material in each box
    /// counts through this list, starting at 0.</param>
    /// <param name="boxes">The boxes, packed into numbers with BlockEntityMicroBlock.ToUint.</param>
    /// <param name="name">What the game calls it. It also decides what the block drops.</param>
    /// <returns>False if it did not work. Then the position is empty.</returns>
    public static bool TryPlace(
        IBlockAccessor blockAccessor, Block chiselledBlock, BlockPos position, Block[] materials, List<uint> boxes, string name = RootName)
    {
        BlockEntityMicroBlock? root = PlaceChiselled(blockAccessor, chiselledBlock, position, materials, boxes);
        if (root == null)
        {
            return false;
        }

        root.BlockName = name;
        return true;
    }

    /// <summary>
    /// Places any chiselled block, without marking it as a root. The parameters are the same as above.
    /// </summary>
    /// <returns>The data of the new block, or null if it did not work.</returns>
    public static BlockEntityMicroBlock? PlaceChiselled(IBlockAccessor blockAccessor, Block chiselledBlock, BlockPos position, Block[] materials, List<uint> boxes)
    {
        blockAccessor.SetBlock(chiselledBlock.Id, position);
        blockAccessor.SpawnBlockEntity(chiselledBlock.EntityClass, position);
        if (blockAccessor.GetBlockEntity(position) is not BlockEntityMicroBlock chiselled)
        {
            // Without its data, the block would be invisible. So take it away again.
            blockAccessor.SetBlock(0, position);
            return null;
        }

        chiselled.BlockIds = Array.ConvertAll(materials, material => GetDarkWood(blockAccessor, material).Id);
        chiselled.VoxelCuboids = boxes;
        DarkSides(chiselled) = 0;
        return chiselled;
    }

    /// <summary>
    /// A log shows bright wood wherever a chisel cuts it. The quartered log of the same wood has bark on its cut
    /// sides too. Everything that is not a log stays as it is.
    /// </summary>
    private static Block GetDarkWood(IBlockAccessor blockAccessor, Block material)
    {
        return material.FirstCodePart() != "log"
            ? material
            : blockAccessor.GetBlock(new AssetLocation($"logquad-placed-{material.Variant["wood"]}-{material.Variant["rotation"]}")) ?? material;
    }

    /// <summary>True if there is a chiselled root or branch at this position that Wildwood placed.</summary>
    public static bool IsRoot(IBlockAccessor blockAccessor, BlockPos position)
    {
        return HasName(blockAccessor, position, RootName) || HasName(blockAccessor, position, BranchName);
    }

    /// <summary>True if there is a chiselled block at this position that has one of the names above.</summary>
    public static bool HasName(IBlockAccessor blockAccessor, BlockPos position, string name)
    {
        return blockAccessor.GetBlockEntity(position) is BlockEntityMicroBlock chiselled && chiselled.BlockName == name;
    }

    /// <summary>True if there is a chiselled part of a giant stump at this position.</summary>
    public static bool IsGiantStump(IBlockAccessor blockAccessor, BlockPos position)
    {
        return blockAccessor.GetBlockEntity(position) is BlockEntityMicroBlock { BlockName: GiantStumpName };
    }

    /// <summary>True for all chiselled wood that gives a log, but is never cut down as a whole.</summary>
    public static bool IsAncientWood(IBlockAccessor blockAccessor, BlockPos position)
    {
        return blockAccessor.GetBlockEntity(position) is BlockEntityMicroBlock
        {
            BlockName: GiantStumpName or AncientTreeName or AncientRootName or HollowTrunkName
        };
    }

    /// <summary>Finds the normal log of the wood that a part of a giant stump is made of, or null.</summary>
    private static Block? FindLogOfStump(IWorldAccessor world, BlockPos position)
    {
        int[]? materialIds = (world.BlockAccessor.GetBlockEntity(position) as BlockEntityMicroBlock)?.BlockIds;
        string? wood = null;
        foreach (int materialId in materialIds ?? Array.Empty<int>())
        {
            // The floor of a hollow trunk also has earth in it.
            wood ??= world.GetBlock(materialId)?.Variant["wood"];
        }

        // Very old and rotten wood has no log of its own, so it gives an aged one.
        return wood == null
            ? null
            : world.GetBlock(new AssetLocation($"log-placed-{wood}-ud")) ?? world.GetBlock(new AssetLocation("log-placed-aged-ud"));
    }

    /// <summary>Finds the log a chiselled block is made of, or null if there is no log in it.</summary>
    public static Block? FindLogInside(IWorldAccessor world, BlockPos position)
    {
        int[]? materialIds = (world.BlockAccessor.GetBlockEntity(position) as BlockEntityMicroBlock)?.BlockIds;
        if (materialIds == null)
        {
            return null;
        }

        foreach (int materialId in materialIds)
        {
            Block material = world.GetBlock(materialId);
            if (material?.Code != null && material.FirstCodePart() == "log")
            {
                return material;
            }

            // Since 0.11.0, see GetDarkWood.
            if (material?.Code != null && material.FirstCodePart() == "logquad")
            {
                return world.GetBlock(new AssetLocation($"log-placed-{material.Variant["wood"]}-ud"));
            }
        }

        return null;
    }

    /// <summary>
    /// The loose stones of a chiselled rock of Wildwood, or null for everything else. The rock itself says what
    /// it gives (the game's rock gives 2 or 3 stones), and a part of a block gives that part of it.
    /// </summary>
    private static ItemStack[]? GetStones(IWorldAccessor world, BlockPos position, float multiplier)
    {
        if (world.BlockAccessor.GetBlockEntity(position) is not BlockEntityMicroBlock { BlockIds: not null, VoxelCuboids: not null } chiselled
            || !IsRockName(chiselled.BlockName))
        {
            return null;
        }

        Block? rock = null;
        int cubes = 0;
        CuboidWithMaterial box = new CuboidWithMaterial();
        foreach (uint packed in chiselled.VoxelCuboids)
        {
            BlockEntityMicroBlock.FromUint(packed, box);
            Block? material = box.Material < chiselled.BlockIds.Length ? world.GetBlock(chiselled.BlockIds[box.Material]) : null;
            if (material?.Code != null && material.FirstCodePart() == "rock")
            {
                rock = material;
                cubes += box.SizeXYZ;
            }
        }

        if (rock == null)
        {
            // The earth of a den, see IsDenEarth.
            return null;
        }

        // Not rock.GetDrops: without solid blocks around it, a rock gives itself as a whole block ("BreakIfFloating").
        // Chiselled blocks are not solid, so that would happen all the time.
        List<ItemStack> stones = new List<ItemStack>();
        foreach (BlockDropItemStack drop in rock.Drops ?? Array.Empty<BlockDropItemStack>())
        {
            if (drop.GetNextItemStack(multiplier * cubes / CubesInBlock) is { StackSize: > 0 } stack)
            {
                stones.Add(stack);
            }
        }

        if (stones.Count == 0 && cubes >= FewestCubesForStone && rock.Drops is { Length: > 0 } drops && drops[0].ResolvedItemstack?.Clone() is { } one)
        {
            one.StackSize = 1;
            stones.Add(one);
        }

        return stones.ToArray();
    }

    /// <summary>True for the names that all of Wildwood's rocks have, also those of older versions since 0.8.0.</summary>
    public static bool IsRockName(string? name)
    {
        return name is ShapeLook.BoulderName or DenModSystem.BlockName || Monolith.IsBlockName(name);
    }

    /// <summary>True for a chiselled block of a den without any rock: earth, roots and dry grass.</summary>
    /// <param name="earth">Receives the soil, gravel or sand in it, or null if there are only roots or dry grass.</param>
    private static bool IsDenEarth(IWorldAccessor world, BlockPos position, out Block? earth)
    {
        earth = null;
        if (world.BlockAccessor.GetBlockEntity(position) is not BlockEntityMicroBlock { BlockName: DenModSystem.BlockName, BlockIds: not null } chiselled)
        {
            return false;
        }

        Block[] materials = Array.ConvertAll(chiselled.BlockIds, id => world.GetBlock(id));
        earth = Array.Find(materials, material => material != null && ForestWorld.IsGroundMaterial(material));
        return !Array.Exists(materials, material => material?.BlockMaterial == EnumBlockMaterial.Stone);
    }

    /// <summary>
    /// Changes the game's method that decides what a chiselled block drops. "Harmony" is a library
    /// that comes with the game. It lets a mod run its own code before a method of the game.
    /// </summary>
    public static void StartChangingDrops()
    {
        if (harmony != null)
        {
            return;
        }

        harmony = new Harmony(HarmonyId);
        harmony.Patch(
            AccessTools.Method(typeof(BlockMicroBlock), nameof(BlockMicroBlock.GetDrops)),
            prefix: new HarmonyMethod(typeof(TreeRoot), nameof(BeforeGetDrops)));
        harmony.Patch(
            AccessTools.Method(typeof(BlockMicroBlock), nameof(BlockMicroBlock.TryToRemoveSoilFirst)),
            prefix: new HarmonyMethod(typeof(TreeRoot), nameof(BeforeRemovingSoil)));
    }

    public static void StopChangingDrops()
    {
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
    }

    /// <summary>
    /// Runs before the game's own method. The names of the parameters are fixed: Harmony uses them
    /// to find the right values.
    /// </summary>
    /// <returns>True: let the game decide. False: use this result and skip the game's method.</returns>
    private static bool BeforeGetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier, ref ItemStack[] __result)
    {
        if (GetStones(world, pos, dropQuantityMultiplier) is { } stones)
        {
            __result = stones;
            return false;
        }

        if (IsDenEarth(world, pos, out Block? earth))
        {
            // Like the whole block of the same earth: soil gives soil without grass.
            __result = earth?.GetDrops(world, pos, byPlayer, dropQuantityMultiplier) ?? Array.Empty<ItemStack>();
            return false;
        }

        if (HasName(world.BlockAccessor, pos, BranchName))
        {
            __result = world.GetItem(new AssetLocation("stick")) is { } stick ? new[] { new ItemStack(stick) } : Array.Empty<ItemStack>();
            return false;
        }

        bool isAncient = IsAncientWood(world.BlockAccessor, pos);
        if (!isAncient && !IsRoot(world.BlockAccessor, pos))
        {
            return true;
        }

        // Ask the log itself, so that a root always gives the same as a normal log. Pieces that are
        // only soil give nothing.
        Block? log = isAncient ? FindLogOfStump(world, pos) : FindLogInside(world, pos);
        __result = log == null ? Array.Empty<ItemStack>() : log.GetDrops(world, pos, byPlayer);
        return false;
    }

    /// <summary>
    /// The game removes only the soil when a player breaks a chiselled block with soil and wood in
    /// it, and the wood stays. That would be annoying for roots and dens, so they break in one go.
    /// </summary>
    /// <returns>True: let the game decide. False: use this result and skip the game's method.</returns>
    private static bool BeforeRemovingSoil(IWorldAccessor world, BlockPos pos, ref bool __result)
    {
        if (!IsRoot(world.BlockAccessor, pos) && !HasName(world.BlockAccessor, pos, HollowTrunkName) && !IsDenEarth(world, pos, out _))
        {
            return true;
        }

        // "False" tells the game that no soil was removed, so it goes on and breaks the block.
        __result = false;
        return false;
    }
}
