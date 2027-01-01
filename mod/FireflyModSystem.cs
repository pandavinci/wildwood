using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// If the mod Fireflies is there, its swarms come often to magical places at night while a player is near. That
/// mod takes them away again in the morning. Nothing of it is copied: this only asks the game for its creature.
/// </summary>
public class FireflyModSystem : ModSystem
{
    private const string ModId = "fireflies";
    private static readonly AssetLocation SwarmCode = new AssetLocation(ModId, "fireflyswarm");

    private const int TickInMilliseconds = 5000;

    // Players see a place from this far away, in blocks.
    private const int LargestDistance = 64;
    private const int ChunksAround = LargestDistance / ForestWorld.ChunkSize;

    // Swarms fly up and down a little, so count them this far above and below the place.
    private const int CountHeight = 24;

    // Roots and stones can lie on the ground. So many blocks above it are searched for free air.
    private const int SearchHeight = 7;

    private const int FewestFireflies = 10;
    private const int MostFireflies = 15;

    private ICoreServerAPI serverApi = null!;
    private EntityProperties swarm = null!;
    private bool hasLoggedError;

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        if (WildwoodConfigFile.Get(api).Fireflies && api.ModLoader.IsModEnabled(ModId))
        {
            // All creatures are known when the world runs, not yet now.
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, Start);
        }
    }

    private void Start()
    {
        EntityProperties? found = serverApi.World.GetEntityType(SwarmCode);
        if (found == null)
        {
            Mod.Logger.Warning("The mod Fireflies has no creature '{0}' any more, so magical places get none.", SwarmCode);
            return;
        }

        swarm = found;
        serverApi.Event.RegisterGameTickListener(OnTick, TickInMilliseconds);
    }

    private void OnTick(float seconds)
    {
        if (!FireflyRules.IsNight(serverApi.World.Calendar.HourOfDay))
        {
            return;
        }

        try
        {
            HashSet<MagicalPlace> places = new HashSet<MagicalPlace>();
            foreach (IPlayer player in serverApi.World.AllOnlinePlayers)
            {
                if (player.Entity is { Alive: true })
                {
                    places.UnionWith(FindPlacesNear(player.Entity.Pos));
                }
            }

            foreach (MagicalPlace place in places)
            {
                TrySpawn(place);
            }
        }
        catch (Exception error)
        {
            // Missing fireflies are harmless. A stopped server is not. So only log it, once.
            if (!hasLoggedError)
            {
                hasLoggedError = true;
                Mod.Logger.Error("Adding fireflies failed. Further errors are not logged.");
                Mod.Logger.Error(error);
            }
        }
    }

    private List<MagicalPlace> FindPlacesNear(EntityPos player)
    {
        List<MagicalPlace> places = new List<MagicalPlace>();
        int chunkX = (int)player.X / ForestWorld.ChunkSize;
        int chunkZ = (int)player.Z / ForestWorld.ChunkSize;
        for (int offsetX = -ChunksAround; offsetX <= ChunksAround; offsetX++)
        {
            for (int offsetZ = -ChunksAround; offsetZ <= ChunksAround; offsetZ++)
            {
                IMapChunk? mapChunk = serverApi.WorldManager.GetMapChunk(chunkX + offsetX, chunkZ + offsetZ);
                if (mapChunk != null)
                {
                    places.AddRange(MagicalPlaces.Find(mapChunk));
                }
            }
        }

        places.RemoveAll(place => player.DistanceTo(new Vec3d(place.X, place.Y, place.Z)) > LargestDistance);
        return places;
    }

    /// <summary>All swarms that are loaded at a place, whoever made them.</summary>
    public int CountSwarms(MagicalPlace place)
    {
        Vec3d middle = new Vec3d(place.X + 0.5, place.Y, place.Z + 0.5);

        // A swarm can drift a few blocks out of the place where it began.
        int radius = FireflyRules.GetRadius(place.Kind) + 6;
        return serverApi.World.GetEntitiesAround(middle, radius, CountHeight, entity => entity.Alive && SwarmCode.Equals(entity.Code)).Length;
    }

    private void TrySpawn(MagicalPlace place)
    {
        // Saved swarms come back together with their chunk. So first all chunks must be there, or too
        // many would be added.
        if (!IsLoaded(place))
        {
            return;
        }

        Random random = serverApi.World.Rand;
        (int x, int z) = FireflyRules.ChooseSpot(place.Kind, place.X, place.Z, random);
        BlockPos? position = FindFreeAir(x, z);
        if (position == null)
        {
            return;
        }

        float temperature = serverApi.World.BlockAccessor.GetClimateAt(position, EnumGetClimateMode.NowValues)?.Temperature ?? 0f;
        if (FireflyRules.ShouldSpawn(place.Kind, serverApi.World.Calendar.HourOfDay, temperature, CountSwarms(place), random.NextDouble()))
        {
            Spawn(position, random);
        }
    }

    private bool IsLoaded(MagicalPlace place)
    {
        int radius = FireflyRules.GetRadius(place.Kind) + 6;
        int chunkY = place.Y / GlobalConstants.ChunkSize;
        for (int chunkX = (place.X - radius) / ForestWorld.ChunkSize; chunkX <= (place.X + radius) / ForestWorld.ChunkSize; chunkX++)
        {
            for (int chunkZ = (place.Z - radius) / ForestWorld.ChunkSize; chunkZ <= (place.Z + radius) / ForestWorld.ChunkSize; chunkZ++)
            {
                if (serverApi.WorldManager.GetChunk(chunkX, chunkY, chunkZ) == null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>The lowest place above the ground or water with two blocks of air. Not above the trees.</summary>
    private BlockPos? FindFreeAir(int x, int z)
    {
        IBlockAccessor blockAccessor = serverApi.World.BlockAccessor;
        BlockPos position = new BlockPos(x, 0, z, 0);
        int ground = blockAccessor.GetTerrainMapheightAt(position);
        for (position.Y = ground + 1; position.Y <= ground + SearchHeight; position.Y++)
        {
            bool isAir = blockAccessor.GetBlock(position).Id == 0
                && blockAccessor.GetBlock(position, BlockLayersAccess.Fluid).Id == 0
                && blockAccessor.GetBlock(position.UpCopy()).Id == 0;
            if (isAir)
            {
                return position;
            }
        }

        return null;
    }

    private void Spawn(BlockPos position, Random random)
    {
        Entity? entity = serverApi.World.ClassRegistry.CreateEntity(swarm);
        if (entity == null)
        {
            return;
        }

        // The two numbers that a swarm of that mod needs.
        entity.WatchedAttributes.SetInt("fireflyCount", random.Next(FewestFireflies, MostFireflies + 1));
        entity.WatchedAttributes.SetInt("movementSeed", random.Next());
        entity.Pos.SetPos(position.X + 0.5, position.Y + 0.25, position.Z + 0.5);
        serverApi.World.SpawnEntity(entity);
    }
}
