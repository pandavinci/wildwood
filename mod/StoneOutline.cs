using System;

namespace Wildwood;

/// <summary>The outline of a standing stone, see NaturalStone. Small and colossal stones share them.</summary>
public enum StoneOutline
{
    Fang,
    Prow,
    Hump,
    Shouldered,
    Wedge,
    Split,
    Waisted,
    Pillar,
}

/// <summary>Which outlines belong to which style.</summary>
public static class StoneOutlines
{
    /// <summary>The outlines of a style. The order must stay: the world seed chooses the number.</summary>
    public static StoneOutline[] GetOutlines(StoneStyle style)
    {
        return style switch
        {
            StoneStyle.Humped => new[] { StoneOutline.Hump, StoneOutline.Shouldered },
            StoneStyle.Pointed => new[] { StoneOutline.Fang, StoneOutline.Prow },
            StoneStyle.Flat => new[] { StoneOutline.Wedge, StoneOutline.Split },
            StoneStyle.Waisted => new[] { StoneOutline.Waisted, StoneOutline.Shouldered },
            _ => new[] { StoneOutline.Pillar, StoneOutline.Hump },
        };
    }

    public static StoneOutline Choose(StoneStyle style, Func<float> nextRandom)
    {
        StoneOutline[] outlines = GetOutlines(style);
        return outlines[(int)(nextRandom() * outlines.Length) % outlines.Length];
    }
}
