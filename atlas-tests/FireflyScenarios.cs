using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Api;
using Atlas.XUnit;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Xunit;
using Xunit.Abstractions;

namespace Wildwood.AtlasTests;

/// <summary>Tests Wildwood together with the mod Fireflies. Its zip must be in the folder testmods.</summary>
[AtlasWorld(
    Seed = 319151634,
    WorldType = "standard",
    PlayStyle = "surviveandbuild",
    Mods = new[] { "../../../../testmods/Fireflies-2.0.zip" })]
public class FireflyScenarios : WildwoodScenarioBase
{
#if FIREFLIES_MISSING
    private const string? SkipReason = "testmods/Fireflies-2.0.zip is missing. Download it from https://mods.vintagestory.at/fireflies.";
#else
    private const string? SkipReason = null;
#endif

    private const int TicksPerSecond = 30;
    private const int Noon = 12;
    private const int Night = 22;

    // Longer than the 8 seconds after which the mod Fireflies removes its swarms by day.
    private const int SecondsOfDay = 12;
    private const int SecondsOfNight = 120;
    private const int SecondsAfterReload = 30;

    private const int ChunksAround = 3;

    // The mod Fireflies adds swarms of its own up to 35 blocks from a player. From here, they stay out of the
    // pond, so all swarms there come from Wildwood. Those need a player within 64 blocks.
    private const int DistanceOfPlayer = 56;

    public FireflyScenarios(ITestOutputHelper output)
        : base(output)
    {
    }

    [AtlasScenario(Skip = SkipReason, TimeoutMs = 1_800_000)]
    public async Task Fireflies_come_to_a_magical_pond_only_at_night()
    {
        LocateResult result = await Locate(LocateKind.MagicPond);
        Assert.True(result.Place != null, $"No magical pond found. {result.Problem}");
        int chunkX = result.Place!.X / GlobalConstants.ChunkSize;
        int chunkZ = result.Place.Z / GlobalConstants.ChunkSize;
        await LoadAroundPond(chunkX, chunkZ);
        MagicalPlace place = Enumerable.Range(0, 9)
            .Select(number => World.Api.WorldManager.GetMapChunk(chunkX + number % 3 - 1, chunkZ + number / 3 - 1))
            .SelectMany(MagicalPlaces.Find)
            .First(found => found.Kind == MagicalKind.Pond);
        BlockPos pond = new BlockPos(place.X, place.Y + 1, place.Z, 0);
        int limit = FireflyRules.GetLimit(MagicalKind.Pond);
        FireflyModSystem fireflies = World.Api.ModLoader.GetModSystem<FireflyModSystem>();

        ITestPlayer player = await World.JoinPlayer("Watcher");

        // Nothing may hurt the player at night, because dead players get no fireflies.
        await player.ExecuteCommand("/gamemode creative");
        BlockPos watchingPlace = FindWatchingPlace(pond);
        await player.TeleportTo(watchingPlace);

        GoToNoonOfWarmestNight(pond);
        await World.Ticks(SecondsOfDay * TicksPerSecond);
        output.WriteLine("Day, {0:F1} degrees: {1} swarms.", GetTemperature(pond), fireflies.CountSwarms(place));
        Assert.Equal(0, fireflies.CountSwarms(place));

        GoToHour(Night);
        float temperature = GetTemperature(pond);
        output.WriteLine("Pond at ={0} {1} ={2}, {3:F1} degrees at night, player at {4}.", place.X, place.Y, place.Z, temperature, watchingPlace);
        Assert.True(
            FireflyRules.ShouldSpawn(MagicalKind.Pond, World.Api.World.Calendar.HourOfDay, temperature, 0, 0),
            $"NOT TESTED: even the warmest night of the year has only {temperature:F1} degrees at this pond.");
        int most = await WatchSwarms(fireflies, place, SecondsOfNight);
        Assert.InRange(most, 1, limit);

        // Without a player near the pond, nothing is added there while it is loaded again.
        await player.TeleportTo(World.Spawn);
        HashSet<long> before = FindSwarms(pond);
        await World.SaveNow();
        for (int x = chunkX - ChunksAround; x <= chunkX + ChunksAround; x++)
        {
            for (int z = chunkZ - ChunksAround; z <= chunkZ + ChunksAround; z++)
            {
                World.Api.WorldManager.UnloadChunkColumn(x, z);
            }
        }

        await World.Ticks(TicksPerSecond);
        Assert.Empty(FindSwarms(pond));
        await LoadAroundPond(chunkX, chunkZ);
        await World.Ticks(TicksPerSecond);
        HashSet<long> after = FindSwarms(pond);
        output.WriteLine("{0} swarms before the chunks were unloaded, {1} after they were loaded again.", before.Count, after.Count);
        Assert.NotEmpty(before);
        Assert.Equal(before.Count, after.Count);

        await player.TeleportTo(watchingPlace);
        Assert.InRange(await WatchSwarms(fireflies, place, SecondsAfterReload), 1, limit);

        GoToHour(Noon);
        await World.Ticks(SecondsOfDay * TicksPerSecond);
        output.WriteLine("Next day: {0} swarms.", fireflies.CountSwarms(place));
        Assert.Equal(0, fireflies.CountSwarms(place));
        CheckLog();
    }

    private Task LoadAroundPond(int chunkX, int chunkZ)
    {
        return LoadLand(chunkX - ChunksAround, chunkZ - ChunksAround, chunkX + ChunksAround, chunkZ + ChunksAround);
    }

    /// <summary>The place on the ground, in one of four directions, whose height is most like that of the pond.</summary>
    private BlockPos FindWatchingPlace(BlockPos pond)
    {
        return BlockFacing.HORIZONTALS
            .Select(side => pond.AddCopy(side, DistanceOfPlayer))
            .Select(place => new BlockPos(place.X, World.Api.World.BlockAccessor.GetRainMapHeightAt(place.X, place.Z) + 1, place.Z, 0))
            .MinBy(place => Math.Abs(place.Y - pond.Y))!;
    }

    /// <summary>The highest number of swarms at one moment.</summary>
    private async Task<int> WatchSwarms(FireflyModSystem fireflies, MagicalPlace place, int seconds)
    {
        List<int> counts = new List<int>();
        for (int second = 0; second < seconds; second++)
        {
            await World.Ticks(TicksPerSecond);
            counts.Add(fireflies.CountSwarms(place));
        }

        output.WriteLine("Swarms at night, once per second: {0}", string.Join(" ", counts));
        return counts.Max();
    }

    /// <summary>The ids of all swarms at the pond, also a little outside of the area that the mod counts.</summary>
    private HashSet<long> FindSwarms(BlockPos pond)
    {
        const int radius = 24;
        Entity[] swarms = World.Api.World.GetEntitiesAround(pond.ToVec3d(), radius, radius, entity => entity.Alive && entity.Code.Domain == "fireflies");
        return swarms.Select(swarm => swarm.EntityId).ToHashSet();
    }

    private float GetTemperature(BlockPos position)
    {
        return World.Api.World.BlockAccessor.GetClimateAt(position, EnumGetClimateMode.NowValues).Temperature;
    }

    /// <summary>Asking the climate for each night of the year is right in both hemispheres.</summary>
    private void GoToNoonOfWarmestNight(BlockPos position)
    {
        IGameCalendar calendar = World.Api.World.Calendar;
        double today = Math.Floor(calendar.TotalDays);
        double warmestDay = Enumerable.Range(1, calendar.DaysPerYear)
            .Select(day => today + day)
            .MaxBy(day => World.Api.World.BlockAccessor
                .GetClimateAt(position, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, day + Night / (double)calendar.HoursPerDay)
                .Temperature);
        calendar.Add((float)((warmestDay - calendar.TotalDays) * calendar.HoursPerDay + Noon));
    }

    /// <summary>Lets the time jump forward to the next time that it is this hour.</summary>
    private void GoToHour(float hour)
    {
        IGameCalendar calendar = World.Api.World.Calendar;
        calendar.Add((hour - calendar.HourOfDay + calendar.HoursPerDay) % calendar.HoursPerDay);
    }
}
