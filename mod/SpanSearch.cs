using System;

namespace Wildwood;

/// <summary>
/// What the span search needs to know about one step along the log. A log can be 2 blocks thick,
/// so one step looks at every column below the log and at the ground beside it.
/// </summary>
/// <param name="LowestGround">Lowest ground directly below the log. 0 where there is a cave.</param>
/// <param name="HighestGround">Highest ground directly below the log.</param>
/// <param name="LowestSideGround">Lowest ground within 2 blocks to the left and right of the log.</param>
/// <param name="WaterSurfaceHeight">Height of the top water block below the log, or -1 if it is dry.</param>
public readonly record struct SpanColumn(int LowestGround, int HighestGround, int LowestSideGround, int WaterSurfaceHeight)
{
    public bool HasWater => WaterSurfaceHeight >= 0;
}

/// <summary>A place where a log can lie across a river or a deep gap.</summary>
/// <param name="FirstOffset">Where the log starts, counted from the search start.</param>
/// <param name="LastOffset">Where the log ends, counted from the search start.</param>
/// <param name="LogBottom">Height of the lowest log block.</param>
public readonly record struct Span(int FirstOffset, int LastOffset, int LogBottom);

/// <summary>
/// Finds a spot for a log that bridges a river or a deep gap.
/// This class knows nothing about the game, so it can be tested without starting a server.
/// </summary>
public static class SpanSearch
{
    // The longest accepted logs, in blocks. Only a thick log over a ravine may have the second
    // length. A thin one that long would not look like a tree any more.
    public const int MaximumLogLength = 30;
    public const int MaximumRavineLogLength = 44;

    // The gap between the banks must be at least this wide, or the log looks pointless.
    public const int MinimumGapWidth = 3;

    // A river needs this many blocks of water, and water in at least half of the gap.
    // Otherwise it is a puddle in a dent.
    public const int MinimumWaterWidth = 3;

    // A ravine must be this deep over most of its width.
    public const int MinimumDepth = 5;
    public const double DeepPartOfGap = 0.6;

    // How many heights above the water of a river are tried.
    public const int HeightsToTry = 14;

    // The log needs at least 4 blocks on each bank, and the last 3 of them must have firm ground
    // on both sides. If they don't, the log may reach further inland.
    public const int MinimumOverlap = 4;
    public const int FirmEndLength = 3;

    // At least this many steps on each bank must be sunk into the ground.
    public const int MinimumSunkSteps = 2;

    // Where the rules allow a dent in a bank, it is at most this much lower than usual.
    private const int DeepestDent = 3;

    /// <summary>What differs between a log over a river and one over a ravine.</summary>
    /// <param name="WalkDistance">How far to walk from the start to find a bank.</param>
    /// <param name="LongestLog">The longest log, in blocks.</param>
    /// <param name="MaximumOverlap">The log reaches at most this far onto each bank.</param>
    /// <param name="AllowedSideDrop">How much lower than the log the ground beside its ends may be.</param>
    /// <param name="AllowedDents">How many steps on each bank may be small dents below the log.</param>
    /// <param name="IsRavine">True: only deep gaps count. False: only rivers count.</param>
    private sealed record Rules(int WalkDistance, int LongestLog, int MaximumOverlap, int AllowedSideDrop, int AllowedDents, bool IsRavine);

    private static readonly Rules RiverRules = new Rules(
        WalkDistance: 24, MaximumLogLength, MaximumOverlap: 7, AllowedSideDrop: 2, AllowedDents: 0, IsRavine: false);

    // The rims of a ravine are often crumbled, so these rules forgive a little more.
    private static readonly Rules ThickRavineRules = new Rules(
        WalkDistance: 36, MaximumRavineLogLength, MaximumOverlap: 10, AllowedSideDrop: 3, AllowedDents: 1, IsRavine: true);

    private static readonly Rules ThinRavineRules = ThickRavineRules with { WalkDistance = 24, LongestLog = MaximumLogLength };

    /// <summary>
    /// Looks for a log across a ravine, along one straight line. The start must be down in the
    /// ravine. It does not matter whether there is water at the bottom.
    /// </summary>
    /// <returns>The highest log position that fits, or null if there is none.</returns>
    public static Span? FindAcrossRavine(Func<int, SpanColumn?> getColumn, int thickness)
    {
        SpanColumn? startColumn = getColumn(0);
        if (startColumn == null)
        {
            return null;
        }

        // A ravine can be very deep. So start at the rims and go down, not at the bottom and go up.
        // The highest possible log lies on top of the lower one of the two sides.
        Rules rules = thickness > 1 ? ThickRavineRules : ThinRavineRules;
        int highestGroundBefore = FindHighestGround(getColumn, -1, rules.WalkDistance);
        int highestGroundBehind = FindHighestGround(getColumn, 1, rules.WalkDistance);
        int highestLogBottom = Math.Min(highestGroundBefore, highestGroundBehind) + 1;

        int floor = Math.Max(startColumn.Value.HighestGround, startColumn.Value.WaterSurfaceHeight);
        int lowestLogBottom = floor + MinimumDepth + 1;

        // First try to sink the log into both rims. If that fails, let it lie on top of flat ones.
        foreach (bool mustBeSunk in new[] { true, false })
        {
            for (int logBottom = highestLogBottom; logBottom >= lowestLogBottom; logBottom--)
            {
                Span? span = TryHeight(getColumn, thickness, logBottom, mustBeSunk, rules);
                if (span != null)
                {
                    return span;
                }
            }
        }

        return null;
    }

    /// <summary>The highest ground on one side of the start, as far as the search may look.</summary>
    private static int FindHighestGround(Func<int, SpanColumn?> getColumn, int direction, int walkDistance)
    {
        int highestGround = -1;
        for (int distance = 1; distance <= walkDistance; distance++)
        {
            SpanColumn? column = getColumn(distance * direction);
            if (column == null)
            {
                break;
            }

            highestGround = Math.Max(highestGround, column.Value.LowestGround);
        }

        return highestGround;
    }

    /// <summary>Looks for a log across a river, along one straight line. The start must be in the water.</summary>
    /// <param name="getColumn">
    /// Returns the step at an offset from the start (0 is the start itself, negative is backwards).
    /// Returns null where nothing may be built.
    /// </param>
    /// <param name="thickness">Thickness of the log in blocks, 1 or 2.</param>
    /// <returns>A low log position that fits, or null if there is none.</returns>
    public static Span? FindAcrossRiver(Func<int, SpanColumn?> getColumn, int thickness)
    {
        SpanColumn? startColumn = getColumn(0);
        if (startColumn == null || !startColumn.Value.HasWater)
        {
            return null;
        }

        // The log may lie directly above the surface. A log that is sunk into both banks looks best.
        // Only if there is none, take one that lies on top of a flat bank.
        int lowestLogBottom = startColumn.Value.WaterSurfaceHeight + 1;
        return TryRiverHeights(getColumn, thickness, lowestLogBottom, mustBeSunk: true)
            ?? TryRiverHeights(getColumn, thickness, lowestLogBottom, mustBeSunk: false);
    }

    private static Span? TryRiverHeights(Func<int, SpanColumn?> getColumn, int thickness, int lowestLogBottom, bool mustBeSunk)
    {
        for (int extraHeight = 0; extraHeight < HeightsToTry; extraHeight++)
        {
            int logBottom = lowestLogBottom + extraHeight;
            Span? span = TryHeight(getColumn, thickness, logBottom, mustBeSunk, RiverRules);
            if (span == null)
            {
                continue;
            }

            if (!mustBeSunk)
            {
                return span;
            }

            // A thick log can be sunk so deep that its top is level with the grass. If it is still
            // sunk in when it lies one block higher, take that, so that more of the log is visible.
            Span? higherSpan = TryHeight(getColumn, thickness, logBottom + 1, mustBeSunk, RiverRules);
            return higherSpan ?? span;
        }

        return null;
    }

    /// <summary>Checks whether a log fits at exactly this height.</summary>
    private static Span? TryHeight(Func<int, SpanColumn?> getColumn, int thickness, int logBottom, bool mustBeSunk, Rules rules)
    {
        int? firstBank = FindBank(getColumn, logBottom, -1, rules.WalkDistance);
        int? lastBank = FindBank(getColumn, logBottom, 1, rules.WalkDistance);
        if (firstBank == null || lastBank == null)
        {
            return null;
        }

        if (!IsWorthBridging(getColumn, logBottom, firstBank.Value, lastBank.Value, rules.IsRavine))
        {
            return null;
        }

        int firstOverlap = MeasureOverlap(getColumn, thickness, logBottom, firstBank.Value, -1, mustBeSunk, rules);
        int lastOverlap = MeasureOverlap(getColumn, thickness, logBottom, lastBank.Value, 1, mustBeSunk, rules);
        if (firstOverlap == 0 || lastOverlap == 0)
        {
            return null;
        }

        // The bank step itself is the first overlapping block, hence the "- 1".
        int firstOffset = firstBank.Value - (firstOverlap - 1);
        int lastOffset = lastBank.Value + (lastOverlap - 1);
        int logLength = lastOffset - firstOffset + 1;
        if (logLength > rules.LongestLog)
        {
            return null;
        }

        return new Span(firstOffset, lastOffset, logBottom);
    }

    /// <summary>
    /// Walks from the start in one direction until the ground carries the log over its full thickness.
    /// </summary>
    private static int? FindBank(Func<int, SpanColumn?> getColumn, int logBottom, int direction, int walkDistance)
    {
        for (int distance = 1; distance <= walkDistance; distance++)
        {
            int offset = distance * direction;
            SpanColumn? column = getColumn(offset);
            if (column == null)
            {
                return null;
            }

            if (column.Value.LowestGround >= logBottom - 1 && !column.Value.HasWater)
            {
                return offset;
            }
        }

        return null;
    }

    /// <summary>True for a real river, or for a ravine that is deep over most of its width.</summary>
    private static bool IsWorthBridging(Func<int, SpanColumn?> getColumn, int logBottom, int firstBank, int lastBank, bool isRavine)
    {
        int gapWidth = lastBank - firstBank - 1;
        if (gapWidth < MinimumGapWidth)
        {
            return false;
        }

        int waterWidth = 0;
        int deepWidth = 0;
        for (int offset = firstBank + 1; offset < lastBank; offset++)
        {
            SpanColumn? column = getColumn(offset);
            if (column == null)
            {
                return false;
            }

            // Ground or water inside the space of the log would be in its way.
            int floor = Math.Max(column.Value.HighestGround, column.Value.WaterSurfaceHeight);
            if (floor >= logBottom)
            {
                return false;
            }

            if (column.Value.HasWater)
            {
                waterWidth++;
            }

            int depth = logBottom - 1 - floor;
            if (depth >= MinimumDepth)
            {
                deepWidth++;
            }
        }

        bool hasEnoughWater = waterWidth >= MinimumWaterWidth && waterWidth * 2 >= gapWidth;
        bool isDeep = deepWidth >= gapWidth * DeepPartOfGap;
        return isRavine ? isDeep : hasEnoughWater;
    }

    /// <summary>Measures how far the log should reach onto a bank. 0 means: this bank is no good.</summary>
    private static int MeasureOverlap(Func<int, SpanColumn?> getColumn, int thickness, int logBottom, int bankOffset, int direction, bool mustBeSunk, Rules rules)
    {
        int sunkSteps = 0;
        int firmSteps = 0;
        int dents = 0;
        for (int overlap = 1; overlap <= rules.MaximumOverlap; overlap++)
        {
            SpanColumn? column = getColumn(bankOffset + (overlap - 1) * direction);
            if (column == null || column.Value.HasWater)
            {
                return 0;
            }

            // The ground must not bury the log completely.
            bool isVisible = column.Value.HighestGround <= logBottom + thickness - 1;
            if (!isVisible)
            {
                return 0;
            }

            // The ground must touch the log everywhere, apart from the dents that the rules allow.
            bool isCarried = column.Value.LowestGround >= logBottom - 1;
            if (!isCarried)
            {
                dents++;
                bool isSmallDent = column.Value.LowestGround >= logBottom - 1 - DeepestDent;
                if (!isSmallDent || dents > rules.AllowedDents)
                {
                    return 0;
                }
            }

            if (column.Value.LowestGround >= logBottom)
            {
                sunkSteps++;
            }

            // Count the firm steps in a row. A dent or a step next to a ledge starts the count again.
            bool isFirm = isCarried && column.Value.LowestSideGround >= logBottom - rules.AllowedSideDrop;
            firmSteps = isFirm ? firmSteps + 1 : 0;

            // The ground behind the end must not drop away either.
            SpanColumn? columnBehind = getColumn(bankOffset + overlap * direction);
            bool isFirmBehind = columnBehind != null && columnBehind.Value.LowestGround >= logBottom - rules.AllowedSideDrop;

            bool isLongEnough = overlap >= MinimumOverlap;
            bool isSunkEnough = !mustBeSunk || sunkSteps >= MinimumSunkSteps;
            if (isLongEnough && isSunkEnough && firmSteps >= FirmEndLength && isFirmBehind)
            {
                return overlap;
            }
        }

        return 0;
    }
}
