using System;

namespace Wildwood;

/// <summary>
/// The settings of the mod. The game keeps them in the file ModConfig/wildwood.json, see
/// WildwoodConfigFile. The name of each property below is also its name in that file.
/// All of them only change land that is generated afterwards.
/// This file does not need the game, so that it can be tested without it.
/// </summary>
public class WildwoodConfig
{
    // The normal shares. The last digits are rounded down, see Shares.IsChosen.
    public const double NormalMossyGroundShare = 0.3333;
    public const double NormalMushroomShare = 0.1666;
    public const double NormalTreeShare = 0.5;

    // More than this would fill the forest, and generating land would take very long.
    private const double LargestAmount = 5;

    // ---- True places these things, false leaves them out. ----

    /// <summary>Low bumps in the ground of forests.</summary>
    public bool RollingGround { get; set; } = true;

    public bool MossCarpets { get; set; } = true;
    public bool RockWalls { get; set; } = true;
    public bool SmallMonoliths { get; set; } = true;
    public bool ColossalMonoliths { get; set; } = true;
    public bool GiantStumps { get; set; } = true;

    /// <summary>Burrows, wolf dens and bear dens, without animals.</summary>
    public bool AnimalDens { get; set; } = true;

    /// <summary>Small new ponds of still water.</summary>
    public bool ForestPonds { get; set; } = true;

    /// <summary>Stones, wood and plants in and around all fresh water: ponds, lakes, creeks and rivers.</summary>
    public bool CreekBanks { get; set; } = true;

    /// <summary>Logs across any water. False is the same as 0 for both amounts of logs across water.</summary>
    public bool LogsAcrossRivers { get; set; } = true;
    public bool LogsAcrossRavines { get; set; } = true;

    /// <summary>Water, ancient trees, roots and plants around colossal monoliths, and some
    /// overgrown ponds with stones and old trees.</summary>
    public bool MagicalPlaces { get; set; } = true;

    /// <summary>Many fireflies at magical places at night. Needs the mod Fireflies.</summary>
    public bool Fireflies { get; set; } = true;

    /// <summary>Giant and medium trunks that lie on the ground, rotted hollow.</summary>
    public bool HollowTrunks { get; set; } = true;

    // ---- Amounts: 1 is normal, 2 is twice as many, 0 is none. ----

    /// <summary>Large boulders, and the small ones at the water.</summary>
    public double BoulderAmount { get; set; } = 1;
    public double FallenLogAmount { get; set; } = 1;
    public double StumpAmount { get; set; } = 1;
    public double DeadTrunkAmount { get; set; } = 1;
    public double RottenLogAmount { get; set; } = 1;

    /// <summary>Logs across rivers.</summary>
    public double LogAcrossRiverAmount { get; set; } = 1;

    /// <summary>Logs across ponds and creeks. They are very rare. Lakes are too wide for a log.</summary>
    public double LogAcrossStillWaterAmount { get; set; } = 1;

    /// <summary>
    /// The one setting for both, up to version 0.9.0. Without a "get", the game still reads it from an old
    /// file, but no longer writes it. So the old value moves into the two new settings.
    /// </summary>
    public double LogAcrossWaterAmount
    {
        set
        {
            LogAcrossRiverAmount = value;
            LogAcrossStillWaterAmount = value;
        }
    }

    /// <summary>Branches, logs and flooded stumps in all fresh water that does not flow.</summary>
    public double SunkenWoodAmount { get; set; } = 1;

    // ---- Shares: 0 is none of them, 0.5 is half of them, 1 is all of them. ----

    /// <summary>Fallen logs that were torn out with their roots.</summary>
    public double ShareOfFallenLogsWithRoots { get; set; } = 0.35;

    /// <summary>Boulders with moss on the rock itself.</summary>
    public double ShareOfBouldersWithMoss { get; set; } = 1;

    /// <summary>Boulders in open land with moss on the ground around them. They need moss on the rock too.</summary>
    public double ShareOfBouldersWithMossyGround { get; set; } = NormalMossyGroundShare;

    public double ShareOfBouldersWithMushrooms { get; set; } = NormalMushroomShare;
    public double ShareOfSmallMonolithsWithTree { get; set; } = NormalTreeShare;

    // The possible places for giant things that are really used. 1 is as common as up to version 0.11.0.
    public double ShareOfGiantStumps { get; set; } = 0.5;

    /// <summary>Also for the trunks beside giant stumps. Medium trunks don't change.</summary>
    public double ShareOfGiantTrunks { get; set; } = 0.5;
    public double ShareOfColossalMonoliths { get; set; } = 0.5;

    /// <summary>
    /// False for normal play: one possible place for a colossal monolith per 10000 x 10000 blocks. True for
    /// testing: one per 1000 x 1000 blocks, and all of them are used.
    /// </summary>
    public bool FrequentColossalMonolithsForTesting { get; set; }

    /// <summary>Replaces numbers that make no sense, for example a share of 7, by the nearest possible one.</summary>
    public void LimitValues()
    {
        BoulderAmount = Math.Clamp(BoulderAmount, 0, LargestAmount);
        FallenLogAmount = Math.Clamp(FallenLogAmount, 0, LargestAmount);
        StumpAmount = Math.Clamp(StumpAmount, 0, LargestAmount);
        DeadTrunkAmount = Math.Clamp(DeadTrunkAmount, 0, LargestAmount);
        RottenLogAmount = Math.Clamp(RottenLogAmount, 0, LargestAmount);
        LogAcrossRiverAmount = Math.Clamp(LogAcrossRiverAmount, 0, LargestAmount);
        LogAcrossStillWaterAmount = Math.Clamp(LogAcrossStillWaterAmount, 0, LargestAmount);
        SunkenWoodAmount = Math.Clamp(SunkenWoodAmount, 0, LargestAmount);
        ShareOfFallenLogsWithRoots = Math.Clamp(ShareOfFallenLogsWithRoots, 0, 1);
        ShareOfBouldersWithMoss = Math.Clamp(ShareOfBouldersWithMoss, 0, 1);
        ShareOfBouldersWithMossyGround = Math.Clamp(ShareOfBouldersWithMossyGround, 0, 1);
        ShareOfBouldersWithMushrooms = Math.Clamp(ShareOfBouldersWithMushrooms, 0, 1);
        ShareOfSmallMonolithsWithTree = Math.Clamp(ShareOfSmallMonolithsWithTree, 0, 1);
        ShareOfGiantStumps = Math.Clamp(ShareOfGiantStumps, 0, 1);
        ShareOfGiantTrunks = Math.Clamp(ShareOfGiantTrunks, 0, 1);
        ShareOfColossalMonoliths = Math.Clamp(ShareOfColossalMonoliths, 0, 1);
    }
}
