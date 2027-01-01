using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Wildwood;

/// <summary>
/// Keeps the game's trees, shrubs and plants away from a new monolith.
/// The game reads the height of the ground from a map before it plants anything, and skips every
/// column where that height is 0. So MonolithModSystem sets the height around its stone to 0, then
/// the game plants the forest, and directly after that this step puts the real heights back.
/// </summary>
public class MonolithClearing : ModSystem
{
    // The chunk whose heights are hidden at the moment, or null.
    private IMapChunk? hiddenChunk;

    // The real heights of the hidden columns. The index is localZ * 32 + localX.
    private readonly List<(int ColumnIndex, ushort Height)> realHeights = new List<(int ColumnIndex, ushort Height)>();

    public override bool ShouldLoad(EnumAppSide side)
    {
        return side == EnumAppSide.Server;
    }

    // The game grows its trees at 0.5. The next steps need the real heights again.
    public override double ExecuteOrder()
    {
        return 0.51;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        api.Event.ChunkColumnGeneration(OnChunkColumnGeneration, EnumWorldGenPass.Vegetation, "standard");
    }

    private void OnChunkColumnGeneration(IChunkColumnGenerateRequest request)
    {
        Restore();
    }

    /// <summary>
    /// Hides the ground in a circle, so that nothing grows there. Parts of the circle outside of the
    /// chunk are left out. A large clearing calls this again for each chunk that it touches.
    /// </summary>
    /// <param name="middleX">Middle of the circle, counted in blocks from the edge of the chunk.</param>
    /// <param name="middleZ">Middle of the circle, counted in blocks from the edge of the chunk.</param>
    public void Hide(IMapChunk mapChunk, int middleX, int middleZ, int radius)
    {
        // Two clearings can touch the same chunk. Then hide both.
        if (hiddenChunk != mapChunk)
        {
            Restore();
        }

        hiddenChunk = mapChunk;
        for (int offsetX = -radius; offsetX <= radius; offsetX++)
        {
            for (int offsetZ = -radius; offsetZ <= radius; offsetZ++)
            {
                bool isInCircle = offsetX * offsetX + offsetZ * offsetZ <= radius * radius;
                int localX = middleX + offsetX;
                int localZ = middleZ + offsetZ;
                bool isInChunk = localX >= 0
                    && localZ >= 0
                    && localX < ForestWorld.ChunkSize
                    && localZ < ForestWorld.ChunkSize;
                if (!isInCircle || !isInChunk)
                {
                    continue;
                }

                int columnIndex = localZ * ForestWorld.ChunkSize + localX;
                realHeights.Add((columnIndex, mapChunk.RainHeightMap[columnIndex]));
                mapChunk.RainHeightMap[columnIndex] = 0;
            }
        }
    }

    /// <summary>Puts the real heights back. Without a hidden chunk, nothing happens.</summary>
    public void Restore()
    {
        if (hiddenChunk == null)
        {
            return;
        }

        foreach ((int columnIndex, ushort height) in realHeights)
        {
            // The crown of a tree beside the clearing may already have raised the height. Keep that.
            ushort currentHeight = hiddenChunk.RainHeightMap[columnIndex];
            hiddenChunk.RainHeightMap[columnIndex] = Math.Max(height, currentHeight);
        }

        realHeights.Clear();
        hiddenChunk = null;
    }
}
