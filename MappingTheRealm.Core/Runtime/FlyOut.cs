using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>What the game says about the character while it flies out of a place.</summary>
/// <param name="Changing">It is mounting, dismounting or casting.</param>
/// <param name="Allowed">It may move, mount and fly here.</param>
/// <param name="Steered">Someone else steers, and that should end the route.</param>
public readonly record struct FlyOutState(bool Mounted, bool InFlight, bool Changing, bool Allowed, bool Steered);

public enum FlyOutStep
{
    /// <summary>Stand still.</summary>
    Wait,
    /// <summary>Stand still and use the mount.</summary>
    Mount,
    /// <summary>It is mounted, so the flight can start.</summary>
    Fly,
    /// <summary>Go down from where it is.</summary>
    Descend,
    /// <summary>It is over, one way or the other. Plan the route again from here.</summary>
    GoOn,
    /// <summary>End the route.</summary>
    Stop
}

/// <summary>
/// Decides step by step how to leave a place where walking did not help: mount, fly past it, and land. The flight itself is
/// a normal route, so there is one of these before it and another one after it.
/// </summary>
/// <param name="landing">Where to fly to.</param>
/// <param name="arrived">Whether it is there already and only has to land.</param>
public sealed class FlyOut(Vector3 landing, bool arrived = false)
{
    public const float MountTimeout = 9;
    public const float MountInterval = 2;
    public const float LandingTimeout = 8;

    private float seconds, nextMount;

    public Vector3 Landing { get; } = landing;
    /// <summary>Whether it goes on because it flew past the place, rather than because it could not.</summary>
    public bool Past => arrived;

    public FlyOutStep Next(in FlyOutState state, float elapsed)
    {
        seconds += elapsed;
        if (state.Steered) return FlyOutStep.Stop;
        if (arrived) return state.InFlight && seconds < LandingTimeout ? FlyOutStep.Descend : FlyOutStep.GoOn;
        if (state is { Mounted: true, Changing: false }) return FlyOutStep.Fly;
        if (seconds >= MountTimeout || !state.Allowed) return FlyOutStep.GoOn;
        if (seconds < nextMount || state.Changing) return FlyOutStep.Wait;
        nextMount = seconds + MountInterval;
        return FlyOutStep.Mount;
    }
}

/// <summary>A place to land, with the lengths of the flight to it and of the walk from there to the goal.</summary>
public readonly record struct LandAndWalk(Vector3 Floor, float FlightLength, float WalkLength)
{
    /// <summary>
    /// The first of the points where a flight can land and from where the rest can be walked. Used for a goal that no flight
    /// reaches, with the points in the order from the goal back along the way on foot.
    /// </summary>
    /// <param name="floor">The ground below a point, if there is any.</param>
    /// <param name="fly">The length of the flight to the ground there, or null when there is none.</param>
    /// <param name="walk">The length of the way from there to the goal, or null when there is none.</param>
    public static async Task<LandAndWalk?> FirstAsync(IEnumerable<Vector3> points, Func<Vector3, Task<Vector3?>> floor,
        Func<Vector3, Task<float?>> fly, Func<Vector3, Task<float?>> walk)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(floor);
        ArgumentNullException.ThrowIfNull(fly);
        ArgumentNullException.ThrowIfNull(walk);
        foreach (var point in points)
        {
            if (await floor(point).ConfigureAwait(false) is not { } ground || MathF.Abs(ground.Y - point.Y) > SameHeight) continue;
            if (await fly(ground).ConfigureAwait(false) is not { } flight || !float.IsFinite(flight)) continue;
            if (await walk(ground).ConfigureAwait(false) is not { } rest || !float.IsFinite(rest)) continue;
            return new(ground, flight, rest);
        }
        return null;
    }

    // Farther up or down it is another floor.
    private const float SameHeight = 1;
}
