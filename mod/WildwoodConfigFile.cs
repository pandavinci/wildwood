using System;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Wildwood;

/// <summary>Reads and writes the file ModConfig/wildwood.json.</summary>
public static class WildwoodConfigFile
{
    private const string FileName = "wildwood.json";

    /// <summary>Returns the settings. The file is only read once, and all parts of the mod share the result.</summary>
    public static WildwoodConfig Get(ICoreAPI api)
    {
        return ObjectCacheUtil.GetOrCreate(api, "wildwood-config", () => Load(api));
    }

    private static WildwoodConfig Load(ICoreAPI api)
    {
        WildwoodConfig config;
        try
        {
            config = api.LoadModConfig<WildwoodConfig>(FileName) ?? new WildwoodConfig();
        }
        catch (Exception error)
        {
            // For example a typing mistake in the file. Don't overwrite it, so the player can repair it.
            api.Logger.Error("[wildwood] Could not read ModConfig/{0}. Wildwood uses its normal settings.", FileName);
            api.Logger.Error(error);
            return new WildwoodConfig();
        }

        try
        {
            // This creates the file at the first start. Later it adds settings that are new in this
            // version, and keeps the values that are already there.
            api.StoreModConfig(config, FileName);
        }
        catch (Exception error)
        {
            api.Logger.Warning("[wildwood] Could not write ModConfig/{0}: {1}", FileName, error.Message);
        }

        config.LimitValues();
        return config;
    }
}
