using System;
using System.Collections.Generic;

namespace Wildwood;

/// <summary>
/// The body of a standing stone. It has a broad foot and gets narrower upwards. Its sides
/// are large uneven planes, its edges are rounded or broken off, and its top is a rough break.
/// Small and colossal stones share it. All lengths are in blocks, counted from the middle of the foot.
/// This file only does the math, so that it can be tested without the game.
/// </summary>
public sealed class NaturalStone
{
    // The profiles give the width at these parts of the height.
    private static readonly double[] ProfileHeights = { 0, 0.15, 0.4, 0.65, 0.85, 1 };

    // A face ends where its surface falls back by more than this per block to the side.
    private const double SteepestFace = 0.8;
    private const double FaceStep = 0.25;

    /// <summary>One plane of the side. Its distance from the middle shrinks with the profile.</summary>
    /// <param name="Drift">How much more or less than the profile the plane leans inwards.</param>
    private readonly record struct Side(double X, double Z, double Distance, double Drift);

    /// <summary>A slanted plane. Everything on its outer side is broken off.</summary>
    private readonly record struct Cut(double X, double Up, double Z, double Offset)
    {
        public double GetDistance(double x, double up, double z) => x * X + up * Up + z * Z - Offset;
    }

    /// <summary>A broken edge: gone is only what lies above its shelf and also outside of its wall.</summary>
    private readonly record struct Notch(Cut Shelf, Cut Wall);

    private readonly double[] profile;
    private readonly double halfWidth;
    private readonly double halfThickness;
    private readonly double roundness;
    private readonly List<Side> sides = new List<Side>();
    private readonly List<Cut> cuts = new List<Cut>();
    private readonly List<Notch> notches = new List<Notch>();
    private readonly float[,,] bumps = new float[13, 19, 13];
    private readonly Func<float> nextRandom;

    // 1 for a colossal stone. The bumps of a small one are smaller.
    private readonly double detail;

    // The cleft in the top of the split stone. Without one, its start is above the top.
    private readonly double cleftStart;
    private readonly double cleftX;
    private readonly double cleftTilt;

    public double Height { get; }

    /// <summary>How far the top is moved to the side.</summary>
    public double LeanX { get; }
    public double LeanZ { get; }

    /// <param name="isSmall">False: the size of a colossal stone.</param>
    /// <param name="hasTree">True: the top stays wide enough for the little tree.</param>
    public NaturalStone(StoneOutline outline, bool isSmall, bool hasTree, Func<float> nextRandom)
    {
        this.nextRandom = nextRandom;
        (double lowest, double highest, halfWidth, halfThickness, double lean, roundness, profile) = GetMeasures(outline);
        detail = isSmall ? 0.4 : 1;
        double heightPart = nextRandom();
        Height = lowest + heightPart * (highest - lowest);
        if (isSmall)
        {
            // A small stone is stouter than a colossal one.
            Height *= Between(0.19, 0.25);
            halfWidth *= 0.4;
            halfThickness *= 0.4;
            lean *= 0.3;
        }
        else
        {
            // The table has the heights of 0.10.0, from 35 to 68 blocks. They looked like towers. With the same foot
            // and about half the height, a colossal stone is as stout as a small one.
            Height = ColossalMonolith.SmallestHeight + (Height - 35) / (68 - 35) * (ColossalMonolith.LargestHeight - ColossalMonolith.SmallestHeight);
            lean *= 0.5;
            double size = 0.94 + 0.06 * heightPart;
            halfWidth *= size;
            halfThickness *= size;
        }

        LeanX = RandomSign() * Between(0.4, 1) * lean;
        LeanZ = RandomSign() * Between(0.1, 0.6) * lean;
        AddSides(outline);
        double crownPitch = hasTree ? 1.35 : outline == StoneOutline.Fang ? 0.75 : 1.0;
        double turn = nextRandom() * 2 * Math.PI;
        for (int number = 0; number < 3; number++)
        {
            double angle = turn + (number + Between(-0.25, 0.25)) * 2 * Math.PI / 3;
            cuts.Add(CreateCut(angle, crownPitch + Between(-0.2, 0.15), Between(0.1, 0.6), Between(0.93, 0.985)));
        }

        // One large plane at the back, where the upper part of the stone split off.
        double split = -Math.PI / 2 + RandomSign() * Between(0.3, 0.5);
        cuts.Add(CreateCut(split, Between(0.14, 0.22), Between(0.9, 1.0), Between(0.35, 0.5)));

        // Chips at the edges. The first one is low, so that the outline is uneven down to the foot. They are
        // at the back and at both sides, so the front stays calm.
        for (int number = 0; number < 4; number++)
        {
            double angle = Math.PI + (int)(nextRandom() * 2.99f) * Math.PI / 2 + RandomSign() * Between(0.15, 0.4);
            double up = 0.14 + 0.2 * number + Between(0, 0.12);
            AddNotch(angle, Between(0.75, 1.0), Between(0.8, 0.95), up);
        }

        double side = RandomSign();
        double sideAngle = side > 0 ? 0 : Math.PI;
        cleftStart = double.MaxValue;
        switch (outline)
        {
            case StoneOutline.Shouldered:
                AddNotch(sideAngle + Between(-0.3, 0.3), Between(0.95, 1.2), Between(0.02, 0.25), Between(0.66, 0.76));
                break;
            case StoneOutline.Wedge when !hasTree:
                cuts.Add(CreateCut(sideAngle + Between(-0.25, 0.25), Between(0.85, 1.0), 0, Between(0.86, 0.92)));
                break;
            case StoneOutline.Split when !hasTree:
                cleftStart = Between(0.72, 0.78) * Height;
                cleftX = Between(-0.15, 0.15) * halfWidth;
                cleftTilt = Between(-0.12, 0.12);
                break;
        }

        for (int x = 0; x < bumps.GetLength(0); x++)
        {
            for (int up = 0; up < bumps.GetLength(1); up++)
            {
                for (int z = 0; z < bumps.GetLength(2); z++)
                {
                    bumps[x, up, z] = nextRandom() - 0.5f;
                }
            }
        }
    }

    /// <summary>The size of the colossal stones. The profile is the width at the ProfileHeights.</summary>
    private static (double Lowest, double Highest, double HalfWidth, double HalfThickness, double Lean, double Roundness, double[] Profile) GetMeasures(StoneOutline outline)
    {
        return outline switch
        {
            StoneOutline.Fang => (48, 68, 8.1, 7.2, 3.6, 9, new[] { 1, 0.9, 0.8, 0.66, 0.5, 0.34 }),
            StoneOutline.Prow => (42, 60, 8.5, 7.9, 2.4, 14, new[] { 1, 0.91, 0.83, 0.74, 0.62, 0.46 }),
            StoneOutline.Hump => (35, 42, 8.8, 7.9, 1.2, 6, new[] { 0.98, 1, 0.92, 0.79, 0.62, 0.42 }),
            StoneOutline.Shouldered => (40, 56, 8.6, 7.2, 2.2, 10, new[] { 1, 0.93, 0.88, 0.82, 0.72, 0.58 }),
            StoneOutline.Wedge => (40, 55, 8.7, 6.8, 1.4, 12, new[] { 1, 0.92, 0.87, 0.83, 0.76, 0.64 }),
            StoneOutline.Split => (40, 54, 8.6, 7.0, 1.2, 9, new[] { 1, 0.91, 0.85, 0.83, 0.77, 0.62 }),
            StoneOutline.Waisted => (42, 60, 8.5, 7.5, 1.6, 8, new[] { 1, 0.86, 0.72, 0.77, 0.8, 0.56 }),
            _ => (46, 68, 7.9, 7.7, 1.8, 12, new[] { 1, 0.88, 0.82, 0.78, 0.73, 0.62 }),
        };
    }

    // ------------------------------------------------------------------ Random numbers

    private double Between(double smallest, double largest)
    {
        return smallest + nextRandom() * (largest - smallest);
    }

    private int RandomSign()
    {
        return nextRandom() < 0.5f ? -1 : 1;
    }

    // ------------------------------------------------------------------ Planning

    /// <summary>Four main sides, and planes that cut the corners between them.</summary>
    private void AddSides(StoneOutline outline)
    {
        bool isProw = outline == StoneOutline.Prow;
        for (int number = 0; number < 4; number++)
        {
            // 0 is east, 1 is south and the front. The prow gets narrower towards its back.
            double angle = number * Math.PI / 2 + Between(-0.09, 0.09);
            angle += !isProw ? 0 : number == 0 ? -0.33 : number == 2 ? 0.33 : 0;
            double distance = number % 2 == 0 ? halfWidth : halfThickness;
            sides.Add(new Side(Math.Cos(angle), Math.Sin(angle), distance * Between(0.94, 1.03), Between(-0.1, 0.1)));

            // Not in the middle between two sides: a plane at 45 degrees would only have ribs of single cells.
            // A distance of 1.41 would leave the whole corner.
            double cornerAngle = (number + 0.5) * Math.PI / 2 + RandomSign() * Between(0.25, 0.42);
            bool isFront = number < 2;
            double part = outline == StoneOutline.Pillar ? Between(1.08, 1.16) : isFront ? Between(1.13, 1.27) : Between(1.05, 1.24);
            double x = Math.Cos(cornerAngle);
            double z = Math.Sin(cornerAngle);
            double reach = Math.Sqrt(halfWidth * halfWidth * x * x + halfThickness * halfThickness * z * z);
            sides.Add(new Side(x, z, reach * part, Between(-0.1, 0.12)));
        }
    }

    /// <param name="pitch">Angle of the plane: 0 stands upright, and a quarter circle lies flat.</param>
    /// <param name="part">Where the plane is, as a part of the width at that height.</param>
    /// <param name="progress">The height of that place: 0 is the ground, 1 the top.</param>
    private Cut CreateCut(double angle, double pitch, double part, double progress)
    {
        double outX = Math.Cos(angle);
        double outZ = Math.Sin(angle);
        double reach = part * GetProfile(progress) * Math.Sqrt(halfWidth * halfWidth * outX * outX + halfThickness * halfThickness * outZ * outZ);
        double flat = Math.Cos(pitch);
        double steep = Math.Sin(pitch);
        return new Cut(flat * outX, steep, flat * outZ, flat * reach + steep * progress * Height);
    }

    private void AddNotch(double angle, double pitch, double part, double progress)
    {
        notches.Add(new Notch(CreateCut(angle, pitch, part, progress), CreateCut(angle + Between(-0.3, 0.3), 0.16, part, progress)));
    }

    // ------------------------------------------------------------------ The shape

    private double GetProgress(double up)
    {
        return Math.Clamp(up / Height, 0, 1);
    }

    private double GetProfile(double progress)
    {
        int next = 1;
        while (next < ProfileHeights.Length - 1 && progress > ProfileHeights[next])
        {
            next++;
        }

        double part = (progress - ProfileHeights[next - 1]) / (ProfileHeights[next] - ProfileHeights[next - 1]);

        // The foot spreads a little where it enters the ground.
        // A colossal stone spreads more and from further up, so that it sits in the ground and is no tower.
        (double spread, double top) = detail < 1 ? (0.07, 0.12) : (0.2, 0.4);
        double foot = Math.Max(0, 1 - progress / top);
        return profile[next - 1] + part * (profile[next] - profile[next - 1]) + spread * foot * foot;
    }

    /// <summary>True if this point belongs to the stone.</summary>
    /// <param name="up">Height above the lowest ground. The foot goes straight down below it.</param>
    /// <param name="hasBumps">False: only the planes, without the bumps and hollows on them.</param>
    public bool IsInside(double x, double up, double z, bool hasBumps = true)
    {
        if (hasBumps)
        {
            // Each side only has steps of half a block, with a rough edge. They look like flaked rock. A step in
            // every cell would look like the grain of wood.
            double Snap(double position) => (Math.Floor(2 * position) + 0.5) / 2;
            bool isRightOrLeft = Math.Abs(x) * halfThickness > Math.Abs(z) * halfWidth;
            (x, z) = isRightOrLeft ? (Snap(x), z) : (x, Snap(z));
        }

        double progress = GetProgress(up);
        double width = GetProfile(progress);
        x -= LeanX * progress;
        z -= LeanZ * progress;
        double smallest = Math.Min(halfWidth, halfThickness) * width;
        if (up >= Height || x * x + z * z > 2.6 * halfWidth * halfWidth)
        {
            return false;
        }

        // 1 is on the plane. The sum rounds the edges where two planes meet.
        double largest = 0;
        double sum = 0;
        foreach (Side side in sides)
        {
            double ratio = (x * side.X + z * side.Z) / (side.Distance * width * (1 + side.Drift * (progress - 0.3)));
            largest = Math.Max(largest, ratio);
            sum += ratio > 0.5 ? Math.Pow(ratio, roundness) : 0;
        }

        // The deepest hollow and the highest bump. This saves most of the work.
        double range = 1.1 * detail / smallest;
        if (largest > 1 + range)
        {
            return false;
        }

        double bump = hasBumps ? GetBump(x, up, z) : 0;
        if (Math.Pow(sum, 1 / roundness) > 1 + bump / smallest)
        {
            return false;
        }

        double above = up + 0.6 * bump;
        if (cuts.Exists(cut => cut.GetDistance(x, above, z) > 0)
            || notches.Exists(notch => notch.Shelf.GetDistance(x, above, z) > 0 && notch.Wall.GetDistance(x, above, z) > 0))
        {
            return false;
        }

        double inCleft = up - cleftStart;
        return inCleft < 0 || Math.Abs(x - cleftX - cleftTilt * inCleft + 0.5 * bump) > 0.25 * detail + 0.13 * inCleft;
    }

    /// <summary>Wide bulges and hollows, and small dents on them.</summary>
    private double GetBump(double x, double up, double z)
    {
        return detail * (1.6 * GetNoise(x, up, z, 10 * detail) + 0.5 * GetNoise(x + 40, up, z, 3 * detail));
    }

    /// <summary>A smooth random value from -0.5 to 0.5. Its hills are about as wide as the spacing.</summary>
    private double GetNoise(double x, double up, double z, double spacing)
    {
        (int First, double Part) Split(double position)
        {
            // The table starts again at its end. 1000 keeps the numbers positive.
            double place = position / spacing + 1000;
            double part = place - Math.Floor(place);
            return ((int)place, part * part * (3 - 2 * part));
        }

        (int firstX, double partX) = Split(x);
        (int firstUp, double partUp) = Split(up);
        (int firstZ, double partZ) = Split(z);
        double result = 0;
        for (int corner = 0; corner < 8; corner++)
        {
            int addX = corner & 1;
            int addUp = (corner >> 1) & 1;
            int addZ = (corner >> 2) & 1;
            double weight = (addX == 1 ? partX : 1 - partX) * (addUp == 1 ? partUp : 1 - partUp) * (addZ == 1 ? partZ : 1 - partZ);
            result += weight * bumps[(firstX + addX) % bumps.GetLength(0), (firstUp + addUp) % bumps.GetLength(1), (firstZ + addZ) % bumps.GetLength(2)];
        }

        return result;
    }

    // ------------------------------------------------------------------ The width of the faces

    /// <summary>How far the front and the back reach to both sides of the middle. Both share one width,
    /// between the narrower and the wider one.</summary>
    public double GetHalfWidth(double up)
    {
        double front = GetHalfFace(1, up);
        double back = GetHalfFace(-1, up);
        return Math.Max(0.7 * Math.Max(front, back), Math.Min(front, back));
    }

    /// <summary>Goes from the middle of a face to both sides, until its surface falls away.</summary>
    /// <param name="side">1 for the front, -1 for the back.</param>
    private double GetHalfFace(int side, double up)
    {
        up = Math.Clamp(up, 0, Height);
        double result = double.MaxValue;
        foreach (int direction in new[] { -1, 1 })
        {
            double depth = GetSurface(side, 0, up);
            double across = 0;
            while (depth > 0)
            {
                double next = GetSurface(side, across + direction * FaceStep, up);
                if (depth - next > SteepestFace * FaceStep)
                {
                    break;
                }

                depth = next;
                across += direction * FaceStep;
            }

            result = Math.Min(result, Math.Abs(across));
        }

        return result;
    }

    /// <summary>Distance from the middle line to the surface of a face, or 0 if there is no rock.</summary>
    private double GetSurface(int side, double across, double up)
    {
        double middleX = LeanX * GetProgress(up);
        double middleZ = LeanZ * GetProgress(up);
        double inside = 0;
        double outside = 2 * halfWidth;
        while (outside - inside > 0.02)
        {
            double depth = (inside + outside) / 2;
            bool isRock = IsInside(middleX + across, up, middleZ + side * depth, hasBumps: false);
            (inside, outside) = isRock ? (depth, outside) : (inside, depth);
        }

        return inside < 0.05 ? 0 : inside;
    }
}
