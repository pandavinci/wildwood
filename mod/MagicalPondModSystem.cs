using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// Puts small boulders, and an old leaning tree or a flooded stump, at the magical ponds that PondModSystem has
/// dug. The plants and the moss come last, see ForestFloorModSystem.
/// </summary>
public class MagicalPondModSystem : ModSystem
{
    // No tree of the game grows up to this distance from the middle.
    private const int ClearingRadius = 9;

    // All stones of a pond lie within this distance of its middle, also upwards.
    private const int StoneReach = 16;

    private ICoreServerAPI serverApi = null!;
    private IWorldGenBlockAccessor blockAccessor = null!;
    private WildwoodConfig config = null!;
    private ForestWorld? forestWorld;
    private MonolithClearing clearing = null!;
    private LCGRandom random = null!;
    private Block? chiselledBlock;
    private bool hasLoggedError;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // After the giant things (0.46 and 0.47). The game grows its trees at 0.5.
    public override double ExecuteOrder()
    {
        return 0.48;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        config = WildwoodConfigFile.Get(api);
        if (!config.MagicalPlaces)
        {
            return;
        }

        clearing = api.ModLoader.GetModSystem<MonolithClearing>();
        api.Event.GetWorldgenBlockAccessor(provider => blockAccessor = provider.GetBlockAccessor(updateHeightmap: true));
        api.Event.InitWorldGenerator(Initialize, "standard");
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.Vegetation, "standard");
    }

    private void Initialize()
    {
        forestWorld = new ForestWorld(serverApi, blockAccessor);
        random = new LCGRandom(serverApi.WorldManager.Seed + 59001);
        chiselledBlock = forestWorld.FindBlock("chiseledblock");
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        IMapChunk mapChunk = request.Chunks[0].MapChunk;
        if (forestWorld == null || chiselledBlock == null || mapChunk.GetModdata<int[]>(PondModSystem.MagicalNoteKey) is not { Length: 3 } note)
        {
            return;
        }

        try
        {
            blockAccessor.BeginColumn();
            Decorate(forestWorld, chiselledBlock, mapChunk, request.ChunkX, request.ChunkZ, note);
            clearing.Hide(mapChunk, note[0] % ForestWorld.ChunkSize, note[2] % ForestWorld.ChunkSize, ClearingRadius);
        }
        catch (Exception error)
        {
            // Missing decoration is harmless. A stopped world generation is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Decorating a magical pond failed at chunk {0}, {1}. Further errors are not logged.", request.ChunkX, request.ChunkZ);
                Mod.Logger.Error(error);
            }
        }
    }

    private void Decorate(ForestWorld world, Block chiselled, IMapChunk mapChunk, int chunkX, int chunkZ, int[] note)
    {
        (int x, int water, int z) = (note[0], note[1], note[2]);
        world.LoadNearbyStructures(chunkX, chunkZ, ForestWorld.ChunkSize);
        Dictionary<(int X, int Z), WaterColumn?> known = new Dictionary<(int X, int Z), WaterColumn?>();
        WaterColumn? GetColumn(int columnX, int columnZ)
        {
            if (!known.TryGetValue((columnX, columnZ), out WaterColumn? column))
            {
                column = world.GetWaterColumn(columnX, columnZ);
                known[(columnX, columnZ)] = column;
            }

            return column;
        }

        MagicalPlaces.Save(mapChunk, MagicalKind.Pond, x, water, z);
        PondShape? pond = FindPond(x, water, z, GetColumn);
        Block? rock = MonolithModSystem.FindLocalRock(serverApi, blockAccessor, mapChunk, x, water, z);
        if (pond == null || rock == null)
        {
            // Nothing is put into ice.
            return;
        }

        Random shapeRandom = new Random(MagicalPondSites.GetShapeSeed(serverApi.WorldManager.Seed, chunkX, chunkZ));
        PondFeatures features = PondFeatures.FromNote(mapChunk.GetModdata<int[]>(PondModSystem.FeaturesNoteKey));
        MagicalPlan plan = MagicalPlan.PlanPond(pond, GetColumn, () => (float)shapeRandom.NextDouble(), features.Formation);
        random.InitPositionSeed(chunkX, chunkZ);
        ShapePlacer placer = new ShapePlacer(blockAccessor, world, chiselled);
        string wood = ShapeLook.GetTreeWood(world.GetClimate(mapChunk, x, water, z).Temperature);
        ShapeLook? stumpLook = ShapeLook.ForWood(serverApi.World, TreeRoot.RootName, wood, 0.95f, 0.5f);
        ShapeLook? treeLook = ShapeLook.ForAncientWood(serverApi.World, TreeRoot.AncientTreeName, wood, 0.9f, 0.3f);
        if (stumpLook != null && treeLook != null)
        {
            placer.Place(plan.Roots, stumpLook, random);
            if (plan.Tree != null)
            {
                placer.Place(plan.Tree.Wood, treeLook, random);
                placer.PlaceLeaves(plan.Tree, wood);
            }
        }

        ForestWorld.KeepSpringsAway(mapChunk, new BlockPos(x, water, z, 0), StoneReach, StoneReach);
        foreach (List<ShapeBlock> boulder in plan.FormationStones.Concat(plan.Boulders))
        {
            placer.Place(boulder, ShapeLook.ForBoulder(rock, config.ShareOfBouldersWithMoss), random);
        }

        if (plan.Formation is PondFormation.Arch or PondFormation.Overhang)
        {
            HangGlowworms(world, RockFormations.FindGlowSpots(plan.FormationStones[0], water), shapeRandom);
        }

        string? weapon = features.HasWeapon ? OldWeapon.TryPlace(serverApi.World, blockAccessor, pond, rock, shapeRandom) : null;

        // Save what is really there. On uneven ground, there may have been no room for the large stones.
        features = features with { Formation = plan.Formation, HasWeapon = weapon != null };
        mapChunk.SetModdata(PondModSystem.FeaturesNoteKey, features.ToNote());
        Mod.Logger.Notification(
            "Magical pond ({0}) with {1} stones, {2} and {3} at the bottom. To see it: /tp ={4} {5} ={6}",
            features.GetName(),
            plan.Boulders.Count,
            plan.Tree != null ? "an old tree" : plan.Roots.Count > 0 ? "a flooded stump" : "no tree",
            weapon ?? "nothing",
            x,
            water + 3,
            z);
    }

    /// <summary>A faint light below the roof of rock.</summary>
    private void HangGlowworms(ForestWorld world, List<(int X, int Y, int Z)> spots, Random shapeRandom)
    {
        const int most = 5;
        Block? glowworm = world.FindBlock("glowworms-base1-short");
        for (int number = 0; number < most && spots.Count > 0 && glowworm != null; number++)
        {
            int index = shapeRandom.Next(spots.Count);
            BlockPos position = new BlockPos(spots[index].X, spots[index].Y, spots[index].Z, 0);
            spots.RemoveAt(index);
            if (blockAccessor.GetBlock(position).Id == 0)
            {
                blockAccessor.SetBlock(glowworm.Id, position);
            }
        }
    }

    /// <summary>Follows the water from the middle of the pond, or gives null if there is no still water.</summary>
    private static PondShape? FindPond(int x, int water, int z, System.Func<int, int, WaterColumn?> getColumn)
    {
        Dictionary<(int X, int Z), int> bottoms = new Dictionary<(int X, int Z), int>();
        Queue<(int X, int Z)> open = new Queue<(int X, int Z)>(new[] { (x, z) });
        while (open.TryDequeue(out (int X, int Z) place))
        {
            bool isInReach = Math.Abs(place.X - x) <= PondShape.Reach && Math.Abs(place.Z - z) <= PondShape.Reach;
            if (!isInReach || bottoms.ContainsKey(place) || getColumn(place.X, place.Z) is not { IsWet: true } column)
            {
                continue;
            }

            bottoms[place] = column.Ground;
            foreach ((int stepX, int stepZ) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                open.Enqueue((place.X + stepX, place.Z + stepZ));
            }
        }

        return bottoms.Count == 0 ? null : new PondShape(water, bottoms);
    }
}
