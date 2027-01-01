namespace Wildwood;

/// <summary>
/// Decides whether something belongs to a share, for example "one in 3 boulders". The share can be
/// changed in the settings. This file only does the math, so that it can be tested without the game.
/// </summary>
public static class Shares
{
    /// <summary>
    /// With the normal share of "one in n", this chooses exactly the numbers that n divides. Earlier
    /// versions of the mod did the same, so a world does not change. A larger share keeps all of them
    /// and adds more.
    /// </summary>
    /// <param name="randomNumber">Looks random and is never negative.</param>
    /// <param name="normallyOneIn">The n of the normal share.</param>
    /// <param name="share">From 0 (never) to 1 (always).</param>
    public static bool IsChosen(int randomNumber, int normallyOneIn, double share)
    {
        // The remainder puts the number into one of n groups, and the rest of it gives a position
        // inside of the group. Together they are a number from 0 to just below 1.
        double positionInGroup = randomNumber / normallyOneIn % 1000 / 1000.0;
        double position = (randomNumber % normallyOneIn + positionInGroup) / normallyOneIn;
        return position < share;
    }

    /// <summary>True if the place for something giant in this map region is really used.</summary>
    /// <param name="question">Each kind has its own, see MonolithSites.GetRandomNumber.</param>
    internal static bool IsRegionUsed(long worldSeed, int regionX, int regionZ, int question, double share)
    {
        return IsChosen(MonolithSites.GetRandomNumber(worldSeed, regionX, regionZ, question), 1, share);
    }
}
