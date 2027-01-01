using System;

namespace Wildwood;

/// <summary>The places that can have fireflies. The numbers are saved with the world.</summary>
public enum MagicalKind
{
    Colossal = 1,
    Pond = 2,
    Monolith = 3,
    Stump = 4,
}

/// <summary>
/// When and how many swarms of fireflies come to a magical place. The hours and the temperature are those of the
/// mod Fireflies, which takes all swarms away in the morning. This file only does the math, so that it can be
/// tested without the game.
/// </summary>
public static class FireflyRules
{
    // Night is from the first hour in the evening to the last one in the morning.
    private const float FirstHour = 19f;
    private const float LastHour = 5f;
    private const float ColdestTemperature = 10f;

    public static bool IsNight(float hourOfDay)
    {
        return hourOfDay >= FirstHour || hourOfDay < LastHour;
    }

    /// <summary>The most swarms at one place.</summary>
    public static int GetLimit(MagicalKind kind)
    {
        return kind switch
        {
            MagicalKind.Colossal => 4,
            MagicalKind.Pond => 3,
            _ => 1,
        };
    }

    /// <summary>Swarms stay this close to the middle of the place, in blocks.</summary>
    public static int GetRadius(MagicalKind kind)
    {
        return kind switch
        {
            MagicalKind.Colossal => 20,
            MagicalKind.Pond => 10,
            MagicalKind.Stump => 13,
            _ => 8,
        };
    }

    /// <summary>True if a new swarm comes now.</summary>
    /// <param name="swarmsNearby">All loaded swarms at the place, also those of the mod Fireflies itself.</param>
    /// <param name="chance">A random number from 0 to 1.</param>
    public static bool ShouldSpawn(MagicalKind kind, float hourOfDay, float temperature, int swarmsNearby, double chance)
    {
        // Small places are only sometimes lit.
        double chancePerTry = kind is MagicalKind.Colossal or MagicalKind.Pond ? 0.5 : 0.08;
        return IsNight(hourOfDay)
            && temperature >= ColdestTemperature
            && swarmsNearby < GetLimit(kind)
            && chance < chancePerTry;
    }

    /// <summary>A random spot at the place. The middle itself is a stone, a stump or water, so stay outside of it.</summary>
    public static (int X, int Z) ChooseSpot(MagicalKind kind, int x, int z, Random random)
    {
        double angle = random.NextDouble() * 2 * Math.PI;
        double smallest = kind switch
        {
            MagicalKind.Colossal => 9,
            MagicalKind.Stump => 8,
            MagicalKind.Monolith => 3,
            _ => 0,
        };
        double distance = smallest + random.NextDouble() * (GetRadius(kind) - 1 - smallest);
        return (x + (int)Math.Round(distance * Math.Cos(angle)), z + (int)Math.Round(distance * Math.Sin(angle)));
    }
}
