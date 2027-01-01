using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Wildwood;

/// <summary>
/// Lets a player cut a whole stump or root plate with one stroke of an axe, like a tree of the game.
/// The game only does this for the logs of living trees. So this remembers which blocks belong to
/// Wildwood's stumps, and breaks the connected ones itself. Everything here runs on the server only.
/// </summary>
public static class TreeFelling
{
    // The list of marked blocks is saved in each chunk (32 x 32 x 32 blocks) under this name.
    private const string StorageKey = "wildwood-wood";
    private const int ChunkSize = 32;

    // The largest of these things has about 60 blocks. This is only a safety limit.
    private const int MostBlocksAtOnce = 300;

    private const string HarmonyId = "wildwood.treefelling";
    private static Harmony? harmony;
    private static ICoreServerAPI? serverApi;

    // True while this code breaks blocks. Then it must not start again.
    private static bool isFelling;

    public static void Start(ICoreServerAPI api)
    {
        if (harmony != null)
        {
            return;
        }

        serverApi = api;
        api.Event.DidBreakBlock += OnBlockBrokenByPlayer;
        api.Event.DidPlaceBlock += OnBlockPlacedByPlayer;

        // Run the two methods below before and after the game breaks the block that the player has hit.
        harmony = new Harmony(HarmonyId);
        harmony.Patch(
            AccessTools.Method(typeof(ItemAxe), nameof(ItemAxe.OnBlockBrokenWith)),
            prefix: new HarmonyMethod(typeof(TreeFelling), nameof(BeforeBlockBroken)),
            postfix: new HarmonyMethod(typeof(TreeFelling), nameof(AfterBlockBroken)));
    }

    public static void Stop()
    {
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
        serverApi = null;
    }

    // ------------------------------------------------------------------ Remembering blocks

    /// <summary>
    /// Remembers that a log or a block of leaves belongs to one of Wildwood's stumps or little trees.
    /// Chiselled roots don't need this. They carry their own name, see TreeRoot.
    /// </summary>
    public static void Mark(IBlockAccessor blockAccessor, BlockPos position)
    {
        if (blockAccessor.GetChunkAtBlockPos(position) is not IServerChunk chunk)
        {
            return;
        }

        List<ushort> marks = ReadMarks(chunk);
        ushort mark = GetIndexInChunk(position);
        if (!marks.Contains(mark))
        {
            marks.Add(mark);
            WriteMarks(chunk, marks);
        }
    }

    private static bool IsMarked(IBlockAccessor blockAccessor, BlockPos position)
    {
        return blockAccessor.GetChunkAtBlockPos(position) is IServerChunk chunk
            && ReadMarks(chunk).Contains(GetIndexInChunk(position));
    }

    private static void RemoveMark(IBlockAccessor blockAccessor, BlockPos position)
    {
        if (blockAccessor.GetChunkAtBlockPos(position) is not IServerChunk chunk)
        {
            return;
        }

        List<ushort> marks = ReadMarks(chunk);
        if (marks.Remove(GetIndexInChunk(position)))
        {
            WriteMarks(chunk, marks);
            chunk.MarkModified();
        }
    }

    // When a player breaks a block or places one, the spot loses its mark. Otherwise a player who
    // builds with logs exactly where a stump was could lose a part of the building.
    private static void OnBlockBrokenByPlayer(IServerPlayer player, int oldBlockId, BlockSelection selection)
    {
        RemoveMark(player.Entity.World.BlockAccessor, selection.Position);
    }

    private static void OnBlockPlacedByPlayer(IServerPlayer player, int oldBlockId, BlockSelection selection, ItemStack usedItem)
    {
        RemoveMark(player.Entity.World.BlockAccessor, selection.Position);
    }

    /// <summary>Numbers all blocks of a chunk, from 0 to 32767.</summary>
    private static ushort GetIndexInChunk(BlockPos position)
    {
        int localX = position.X % ChunkSize;
        int localY = position.Y % ChunkSize;
        int localZ = position.Z % ChunkSize;
        return (ushort)((localY * ChunkSize + localZ) * ChunkSize + localX);
    }

    private static List<ushort> ReadMarks(IServerChunk chunk)
    {
        byte[]? bytes = chunk.GetServerModdata(StorageKey);
        if (bytes == null)
        {
            return new List<ushort>();
        }

        ushort[] marks = new ushort[bytes.Length / sizeof(ushort)];
        Buffer.BlockCopy(bytes, 0, marks, 0, marks.Length * sizeof(ushort));
        return new List<ushort>(marks);
    }

    private static void WriteMarks(IServerChunk chunk, List<ushort> marks)
    {
        byte[] bytes = new byte[marks.Count * sizeof(ushort)];
        Buffer.BlockCopy(marks.ToArray(), 0, bytes, 0, bytes.Length);
        chunk.SetServerModdata(StorageKey, bytes);
    }

    // ------------------------------------------------------------------ Felling

    /// <summary>
    /// Runs before the game breaks the block. It must look for the other parts now, because the block
    /// that connects them is gone afterwards. The names of the parameters are fixed: Harmony uses
    /// them to find the right values. "__state" is handed over to the method below.
    /// </summary>
    private static void BeforeBlockBroken(IWorldAccessor world, BlockSelection blockSel, out List<BlockPos>? __state)
    {
        __state = null;

        // In singleplayer, this also gets called for the client side of the game. Ignore that.
        bool isServer = world.Side == EnumAppSide.Server;
        if (!isServer || isFelling || blockSel == null)
        {
            return;
        }

        __state = FindConnectedParts(world.BlockAccessor, blockSel.Position);
    }

    /// <summary>Runs after the game has broken the block, and breaks the rest.</summary>
    private static void AfterBlockBroken(ItemAxe __instance, IWorldAccessor world, Entity byEntity, ItemSlot itemslot, List<BlockPos>? __state)
    {
        if (__state == null || __state.Count == 0 || byEntity is not EntityPlayer { Player: IPlayer player })
        {
            return;
        }

        isFelling = true;
        try
        {
            BreakParts(__instance, world, byEntity, itemslot, player, __state);
        }
        catch (Exception error)
        {
            // An error here would otherwise disturb the player's connection. So only log it.
            serverApi?.Logger.Error("[wildwood] Cutting down a stump failed.");
            serverApi?.Logger.Error(error);
        }
        finally
        {
            isFelling = false;
        }
    }

    /// <summary>
    /// Finds all parts of the stump, root plate or little tree that a block belongs to. The list does
    /// not contain the block itself. It is empty if the block is not one of Wildwood's.
    /// </summary>
    private static List<BlockPos> FindConnectedParts(IBlockAccessor blockAccessor, BlockPos start)
    {
        List<BlockPos> parts = new List<BlockPos>();
        if (!IsOurs(blockAccessor, start))
        {
            return parts;
        }

        // Walk from block to block. Parts may also touch with only an edge or a corner.
        HashSet<BlockPos> knownPositions = new HashSet<BlockPos> { start.Copy() };
        Queue<BlockPos> openPositions = new Queue<BlockPos>();
        openPositions.Enqueue(start.Copy());
        while (openPositions.Count > 0)
        {
            BlockPos position = openPositions.Dequeue();
            for (int neighbour = 0; neighbour < 27; neighbour++)
            {
                // Counts through all steps of -1, 0 and 1 in the three directions.
                int stepX = neighbour % 3 - 1;
                int stepY = neighbour / 3 % 3 - 1;
                int stepZ = neighbour / 9 - 1;
                BlockPos next = position.AddCopy(stepX, stepY, stepZ);
                if (!knownPositions.Add(next) || !IsOurs(blockAccessor, next))
                {
                    continue;
                }

                parts.Add(next);
                openPositions.Enqueue(next);
                if (parts.Count >= MostBlocksAtOnce)
                {
                    return parts;
                }
            }
        }

        return parts;
    }

    /// <summary>
    /// True if Wildwood placed this block as a part of a stump, root plate or little tree. Living
    /// trees, buildings and chiselled blocks made by players never count.
    /// </summary>
    private static bool IsOurs(IBlockAccessor blockAccessor, BlockPos position)
    {
        if (TreeRoot.IsRoot(blockAccessor, position))
        {
            return true;
        }

        // Check the kind of block first. It is much quicker than reading the marks.
        Block block = blockAccessor.GetBlock(position);
        bool canBeMarked = block.Code != null && block.FirstCodePart() is "log" or "leaves";
        return canBeMarked && IsMarked(blockAccessor, position);
    }

    private static void BreakParts(ItemAxe axe, IWorldAccessor world, Entity byEntity, ItemSlot axeSlot, IPlayer player, List<BlockPos> parts)
    {
        bool isCreative = player.WorldData.CurrentGameMode == EnumGameMode.Creative;
        EnumItemDamageSource[]? damagedBy = axe.GetDamagedBy(axeSlot);
        bool wearsOut = damagedBy != null && Array.IndexOf(damagedBy, EnumItemDamageSource.BlockBreaking) >= 0;
        foreach (BlockPos position in parts)
        {
            // The slot is empty as soon as the axe is broken. Then the rest stays.
            if (axeSlot.Itemstack == null)
            {
                return;
            }

            // Skip blocks on land that belongs to somebody else.
            EnumWorldAccessResponse access = world.Claims.TestAccess(player, position, EnumBlockAccessFlags.BuildOrBreak);
            if (access != EnumWorldAccessResponse.Granted)
            {
                continue;
            }

            // Look at the block before it is gone. Lumps of soil and leaves don't wear out the axe.
            Block block = world.BlockAccessor.GetBlock(position);
            bool isWood = block.FirstCodePart() == "log" || TreeRoot.FindLogInside(world, position) != null;

            // This also drops the items, but not for players in creative mode.
            world.BlockAccessor.BreakBlock(position, player);
            RemoveMark(world.BlockAccessor, position);
            if (isWood && wearsOut && !isCreative)
            {
                axe.DamageItem(world, byEntity, axeSlot);
            }
        }
    }
}
