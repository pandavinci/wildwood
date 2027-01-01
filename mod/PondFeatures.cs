using System;

namespace Wildwood;

/// <summary>Large natural stones at a magical pond. The numbers are saved with the world, so never change them.</summary>
public enum PondFormation
{
    None = 0,
    StoneRing = 1,
    Arch = 2,
    LeaningRock = 3,
    BalancedStones = 4,
    Island = 5,
    Overhang = 6,
}

/// <summary>
/// What makes a magical pond special. Each one is very deep, has a rock formation, or both.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
/// <param name="Formation">The rock formation.</param>
/// <param name="Depth">Blocks of water in the middle, or 0 for a shallow pond.</param>
/// <param name="HasWeapon">True if an old weapon stands at the bottom.</param>
public sealed record PondFeatures(PondFormation Formation, int Depth, bool HasWeapon)
{
    public const int SmallestDepth = 12;
    public const int LargestDepth = 25;

    private const int PercentDeep = 45;
    private const int PercentWeapon = 20;

    // See MonolithSites.GetRandomNumber.
    private const int Question = 740;

    // A deep pond keeps its dark middle free. Half of them have no formation at all.
    private static readonly PondFormation[] DeepFormations = { PondFormation.StoneRing, PondFormation.Arch, PondFormation.BalancedStones, PondFormation.Overhang };
    private static readonly PondFormation[] ShallowFormations =
    {
        PondFormation.StoneRing, PondFormation.Arch, PondFormation.LeaningRock, PondFormation.BalancedStones, PondFormation.Island, PondFormation.Overhang,
    };

    /// <summary>What the pond of this chunk should become, if the ground allows it.</summary>
    /// <param name="mayBeDeep">False if there is a cave below, for example.</param>
    public static PondFeatures Choose(long worldSeed, int chunkX, int chunkZ, bool mayBeDeep = true)
    {
        int Ask(int number, int answers) => MonolithSites.GetRandomNumber(worldSeed, chunkX, chunkZ, Question + number) % answers;
        if (!mayBeDeep || Ask(0, 100) >= PercentDeep)
        {
            return new PondFeatures(ShallowFormations[Ask(1, ShallowFormations.Length)], 0, false);
        }

        PondFormation formation = Ask(2, 2) == 0 ? PondFormation.None : DeepFormations[Ask(3, DeepFormations.Length)];
        return new PondFeatures(formation, SmallestDepth + Ask(4, LargestDepth - SmallestDepth + 1), Ask(5, 100) < PercentWeapon);
    }

    /// <summary>For the note that is saved with the chunk.</summary>
    public int[] ToNote()
    {
        return new[] { (int)Formation, Depth, HasWeapon ? 1 : 0 };
    }

    /// <summary>Ponds from before 0.10.0 have no such note, and nothing special.</summary>
    public static PondFeatures FromNote(int[]? note)
    {
        return note is { Length: >= 3 } && Enum.IsDefined((PondFormation)note[0])
            ? new PondFeatures((PondFormation)note[0], note[1], note[2] == 1)
            : new PondFeatures(PondFormation.None, 0, false);
    }

    /// <summary>For the search. A weapon stays a surprise for the player. The log of the server names it.</summary>
    public string GetName()
    {
        string stones = Formation switch
        {
            PondFormation.StoneRing => " in a ring of stones",
            PondFormation.Arch => " with a rock arch",
            PondFormation.LeaningRock => " with a leaning rock",
            PondFormation.BalancedStones => " with balanced stones",
            PondFormation.Island => " with a tree on an island",
            PondFormation.Overhang => " below an overhanging rock",
            _ => "",
        };
        return (Depth > 0 ? "very deep magical pond" : "magical pond") + stones;
    }
}
