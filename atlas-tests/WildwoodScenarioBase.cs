using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Atlas.XUnit;
using Vintagestory.API.Server;
using Xunit;
using Xunit.Abstractions;

namespace Wildwood.AtlasTests;

/// <summary>What all tests on a real server need.</summary>
public abstract class WildwoodScenarioBase : AtlasScenarioBase
{
    // Land is loaded in squares of this many chunks per side.
    private const int BatchSize = 8;

    // About 5 minutes, because the game makes about 30 ticks per second.
    protected const int LongestBatchTicks = 9000;

    // About 25 minutes for a search that has to generate land at all of its places.
    private const int LongestSearchTicks = 45000;

    protected readonly ITestOutputHelper output;

    protected WildwoodScenarioBase(ITestOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>Generates an area and keeps it loaded. Both ends belong to the area.</summary>
    protected async Task LoadLand(int firstChunkX, int firstChunkZ, int lastChunkX, int lastChunkZ)
    {
        Stopwatch watch = Stopwatch.StartNew();
        for (int chunkX = firstChunkX; chunkX <= lastChunkX; chunkX += BatchSize)
        {
            for (int chunkZ = firstChunkZ; chunkZ <= lastChunkZ; chunkZ += BatchSize)
            {
                bool isLoaded = false;
                ChunkLoadOptions options = new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => isLoaded = true };
                int endX = Math.Min(chunkX + BatchSize - 1, lastChunkX);
                int endZ = Math.Min(chunkZ + BatchSize - 1, lastChunkZ);
                World.Api.WorldManager.LoadChunkColumnPriority(chunkX, chunkZ, endX, endZ, options);
                await World.Until(() => isLoaded, LongestBatchTicks);
            }
        }

        // Land that exists already takes nearly no time. The first test with a large area shows the real cost.
        int chunks = (lastChunkX - firstChunkX + 1) * (lastChunkZ - firstChunkZ + 1);
        output.WriteLine(
            "{0} x {1} chunks loaded in {2:F0} seconds, {3:F0} ms per chunk.",
            lastChunkX - firstChunkX + 1, lastChunkZ - firstChunkZ + 1, watch.Elapsed.TotalSeconds, watch.Elapsed.TotalMilliseconds / chunks);
        PrintTimeAndMemory("Land is ready");
    }

    /// <summary>Does the same as "/wildwood locate", from the spawn.</summary>
    protected async Task<LocateResult> Locate(LocateKind kind)
    {
        Stopwatch watch = Stopwatch.StartNew();
        LocateResult? result = null;
        LocateModSystem locator = World.Api.ModLoader.GetModSystem<LocateModSystem>();
        bool hasStarted = locator.TryLocate(kind, World.Spawn.X, World.Spawn.Z, () => true, answer => result = answer);
        Assert.True(hasStarted, "Another search is still going on.");
        await World.Until(() => result != null, LongestSearchTicks);
        output.WriteLine(
            "{0}: {1}, distance {2}, {3} places checked, {4:F0} seconds. {5}",
            kind, result!.Place?.ToString() ?? "not found", result.Distance, result.CheckedPlaces, watch.Elapsed.TotalSeconds, result.Problem);
        PrintTimeAndMemory("Search is over");
        return result;
    }

    /// <summary>
    /// Fails if the log has a warning or an error about Wildwood. Only the start of the game and the
    /// tests so far are in it. Complaints about other things are counted, but allowed.
    /// </summary>
    protected void CheckLog()
    {
        // Not only the source counts, because Wildwood reports missing blocks through the game's own log.
        string[] ours = World.BootDiagnostics
            .Where(entry => $"{entry.Source} {entry.SourceHint} {entry.Message}".Contains("wildwood", StringComparison.OrdinalIgnoreCase))
            .Select(entry => $"{entry.Level}: {entry.Message}")
            .ToArray();
        output.WriteLine("Warnings and errors: {0} about Wildwood, {1} others.", ours.Length, World.BootDiagnostics.Count - ours.Length);
        Assert.True(ours.Length == 0, "The log has complaints about Wildwood:\n" + string.Join("\n", ours));
    }

    protected void PrintTimeAndMemory(string moment)
    {
        using Process process = Process.GetCurrentProcess();
        output.WriteLine(
            "{0}: {1:F0} seconds after the start of the test program, highest memory use so far {2} MB.",
            moment, (DateTime.Now - process.StartTime).TotalSeconds, process.PeakWorkingSet64 / 1024 / 1024);
    }
}
