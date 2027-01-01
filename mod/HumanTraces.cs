using System;

namespace Wildwood;

/// <summary>
/// Knows where people lived, if the mods Forgotten Cities and River Bridges are installed. Both put a
/// plain function into the game's ObjectCache, so no mod needs the other one. The functions only depend
/// on the world seed and the position. Without them, there are simply no cities and no bridges.
/// This file does not need the game, so that it can be tested without it.
/// </summary>
public sealed class HumanTraces
{
    // What the function of Forgotten Cities answers.
    public const int Wilderness = 0;
    public const int City = 1;
    public const int Farmland = 2;

    /// <summary>No log bridge lies this close to a bridge that people built, in blocks.</summary>
    public const int DistanceToBridges = 15;

    private const string LandUseKey = "forgottencities:landuse";
    private const string BridgeKey = "riverbridges:near";

    // People took away the small boulders and left some of the large ones. Out of 100.
    private const int SmallBouldersKept = 4;
    private const int LargeBouldersKept = 35;
    private const int LogBridgesKept = 25;

    // Both are looked up only when the first chunk asks, because the other mods may start after this one.
    private readonly Lazy<Func<int, int, int>?> landUse;
    private readonly Lazy<Func<int, int, int, bool>?> nearBridge;
    private readonly Action<string, Exception> logWarning;

    // Several threads can generate land at the same time, and all of them must see a failure.
    private volatile bool hasFailed;

    /// <param name="lookUp">Finds a function by its key, or gives null.</param>
    /// <param name="logWarning">Writes one warning if a function of the other mods fails.</param>
    public HumanTraces(Func<string, object?> lookUp, Action<string, Exception> logWarning)
    {
        this.logWarning = logWarning;
        landUse = new Lazy<Func<int, int, int>?>(() => lookUp(LandUseKey) as Func<int, int, int>);
        nearBridge = new Lazy<Func<int, int, int, bool>?>(() => lookUp(BridgeKey) as Func<int, int, int, bool>);
    }

    /// <summary>Wilderness, City or Farmland.</summary>
    public int GetLandUse(int x, int z)
    {
        return Ask(LandUseKey, () => landUse.Value?.Invoke(x, z) ?? Wilderness, Wilderness);
    }

    /// <summary>True if a bridge that people built is too close for a log bridge.</summary>
    public bool IsNearBridge(int x, int z)
    {
        return Ask(BridgeKey, () => nearBridge.Value?.Invoke(x, z, DistanceToBridges) ?? false, false);
    }

    private T Ask<T>(string key, Func<T> question, T answerWithoutMod)
    {
        if (hasFailed)
        {
            return answerWithoutMod;
        }

        try
        {
            return question();
        }
        catch (Exception error)
        {
            lock (this)
            {
                if (!hasFailed)
                {
                    hasFailed = true;
                    logWarning($"The function '{key}' of another mod failed. Wildwood ignores cities and bridges from now on.", error);
                }
            }

            return answerWithoutMod;
        }
    }

    /// <summary>True if a boulder still lies here.</summary>
    /// <param name="randomNumber">Follows from the position of the boulder. Never negative.</param>
    public static bool KeepsBoulder(int landUse, bool isLarge, int randomNumber)
    {
        return landUse is not (City or Farmland) || randomNumber % 100 < (isLarge ? LargeBouldersKept : SmallBouldersKept);
    }

    /// <summary>True if a fallen log may still cross a gap here.</summary>
    /// <param name="randomNumber">Follows from the position of the chunk. Never negative.</param>
    public static bool KeepsLogBridge(int landUse, int randomNumber)
    {
        return landUse != City || randomNumber % 100 < LogBridgesKept;
    }
}
