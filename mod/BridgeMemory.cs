using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// Remembers where the last log bridges are, so that the next one keeps its distance.
/// shortcut: this is forgotten when the server restarts, so two bridges can end up closer together
/// at the edge of the land explored before. Store it in the save game if that ever bothers someone.
/// </summary>
public class BridgeMemory
{
    // Old entries are dropped after this many, so the list never grows without limit.
    private const int MostRemembered = 500;

    private readonly Queue<(int X, int Z)> bridges = new Queue<(int X, int Z)>();

    public void Remember(int x, int z)
    {
        bridges.Enqueue((x, z));
        if (bridges.Count > MostRemembered)
        {
            bridges.Dequeue();
        }
    }

    /// <summary>True if a remembered bridge is closer than this distance, in blocks.</summary>
    public bool HasBridgeNear(int x, int z, int distance)
    {
        foreach ((int bridgeX, int bridgeZ) in bridges)
        {
            // Pythagoras, without the square root. "long" because the squares get large.
            long differenceX = bridgeX - x;
            long differenceZ = bridgeZ - z;
            if (differenceX * differenceX + differenceZ * differenceZ < (long)distance * distance)
            {
                return true;
            }
        }

        return false;
    }
}
