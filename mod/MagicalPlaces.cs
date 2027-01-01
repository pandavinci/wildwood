using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Wildwood;

/// <summary>A place that can have fireflies. Y is the height of its ground or water.</summary>
public readonly record struct MagicalPlace(MagicalKind Kind, int X, int Y, int Z);

/// <summary>
/// The list of magical places. It is saved with the chunk of each place, so it is still there after a restart.
/// </summary>
public static class MagicalPlaces
{
    private const string NoteKey = "wildwood-magicalplaces";
    private const int NumbersPerPlace = 4;

    public static void Save(IMapChunk mapChunk, MagicalKind kind, int x, int y, int z)
    {
        List<MagicalPlace> places = Find(mapChunk);

        // Another mod may generate a chunk twice.
        if (places.Exists(place => place.X == x && place.Z == z))
        {
            return;
        }

        places.Add(new MagicalPlace(kind, x, y, z));
        List<int> numbers = new List<int>();
        foreach (MagicalPlace place in places)
        {
            numbers.AddRange(new[] { (int)place.Kind, place.X, place.Y, place.Z });
        }

        mapChunk.SetModdata(NoteKey, numbers.ToArray());
    }

    public static List<MagicalPlace> Find(IMapChunk mapChunk)
    {
        List<MagicalPlace> places = new List<MagicalPlace>();
        int[] numbers = mapChunk.GetModdata<int[]>(NoteKey) ?? Array.Empty<int>();
        for (int index = 0; index + NumbersPerPlace <= numbers.Length; index += NumbersPerPlace)
        {
            places.Add(new MagicalPlace((MagicalKind)numbers[index], numbers[index + 1], numbers[index + 2], numbers[index + 3]));
        }

        return places;
    }
}
