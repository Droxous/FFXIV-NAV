using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Navigation.Terrain;

// The last resort without any way: small places where only the map breaks off, but not the ground.
public static partial class GroundRoutes
{
    internal const float GapWidth = 3;
    internal const float GapRise = 1;
    // Lower than both sides by more than a step, it could not get out again.
    private const float GapSag = 0.6f;
    private const float GapSpacing = 0.25f;
    private const int MostGaps = 30;
    // The map ends exactly one body radius before a wall, so touching it is normal.
    private const float GapTouching = -0.05f;

    /// <summary>The narrowest gap between the ground that can be walked to and the ground around the goal that is safe to go over.</summary>
    /// <param name="maxDrop">How much lower it may go on.</param>
    /// <param name="allows">Whether this gap may be tried.</param>
    internal static (Vector3 From, Vector3 To)? FindGap(NavWorld world, PointLocator locator, Vector3 from, Vector3 to,
        Func<Aabb, BodyQueries?> collision, float maxDrop, Func<Vector3, Vector3, bool> allows, CancellationToken cancel = default)
    {
        if (!LocateStart(locator, ref from, out var start) || !LocateGoal(world, locator, start, to, out var goal, out _) ||
            PieceReach.Get(world).CanWalk(start, goal, cancel)) return null;
        // From a height where the character is hurt, other ways are better.
        maxDrop = MathF.Min(maxDrop, HeavyDrop.Height - 1);
        foreach (var (near, far) in GroundGap.Small(world, start, goal, GapWidth, GapRise, maxDrop, MostGaps, cancel))
        {
            cancel.ThrowIfCancellationRequested();
            if (allows(near, far) && collision(new Aabb(near, near).Encapsulate(far).Expand(3)) is { } body && IsSafeGap(body, near, far))
                return (near, PastGap(world, locator, body, near, far, goal, to));
        }
        return null;
    }

    /// <summary>A little farther on the other side, so that it doesn't stop on the edge.</summary>
    private static Vector3 PastGap(NavWorld world, PointLocator locator, BodyQueries body, Vector3 near, Vector3 far, long goal, Vector3 to)
    {
        var across = new Vector3(far.X - near.X, 0, far.Z - near.Z);
        if (across.Length() < 0.05f) across = new(to.X - near.X, 0, to.Z - near.Z);
        if (across.Length() < 0.05f) return far;
        across = Vector3.Normalize(across);
        foreach (var distance in (ReadOnlySpan<float>)[0.75f, 0.5f, 0.25f])
        {
            var p = far + across * distance;
            var poly = locator.Locate(p, GroundTiles.Body.StepHeight);
            if (poly == PolyRef.None || !PieceReach.Get(world).CanWalk(poly, goal)) continue;
            p.Y = locator.HeightAt(poly, p.X, p.Z);
            if (body.SweepClear(far, p, GapTouching)) return p;
        }
        return far;
    }

    /// <summary>Whether the ground goes on between the two points, and nothing stands in the way above it.</summary>
    internal static bool IsSafeGap(BodyQueries body, Vector3 near, Vector3 far)
    {
        // Steps up to half a yalm are below the body, and the highest side is where it goes over.
        var top = MathF.Max(near.Y, far.Y);
        var (above, beyond) = (near with { Y = top }, far with { Y = top });
        if (!body.SweepClear(near, above, GapTouching) || !body.SweepClear(above, beyond, GapTouching) ||
            !body.SweepClear(beyond, far, GapTouching)) return false;
        var lowest = MathF.Min(near.Y, far.Y) - GapSag;
        var parts = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(new(near.X, near.Z), new(far.X, far.Z)) / GapSpacing));
        var missing = false;
        for (var i = 0; i <= parts; i++)
        {
            var p = Vector3.Lerp(near, far, (float)i / parts);
            var ground = body.HasGround(p.X, p.Z, lowest, top + 0.5f);
            // A crack this narrow doesn't let the body through.
            if (!ground && missing) return false;
            missing = !ground;
        }
        return true;
    }
}
