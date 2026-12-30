using MappingTheRealm.Navigation.Movement;
using MappingTheRealm.Runtime;
using MappingTheRealm.Scene;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace MappingTheRealm.Navigation;

/// <summary>An empty route, because planning took too long.</summary>
internal sealed class LateRoute : List<Waypoint>
{
    private LateRoute(string reason) => Reason = reason;

    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    /// <summary>For one search on the ground. It does not include waiting for the map to be built.</summary>
    internal static readonly TimeSpan WalkLimit = TimeSpan.FromSeconds(15);
    /// <summary>For each try to get around something, so that time is left for the plain route.</summary>
    internal static readonly TimeSpan DetourLimit = TimeSpan.FromSeconds(3);
    internal string Reason { get; }
    internal static LateRoute Flight() => new($"No flight route found within {Limit.TotalSeconds:F0} seconds");
    internal static LateRoute Walk() => new($"No walking route found within {WalkLimit.TotalSeconds:F0} seconds");
}

internal enum WalkGoal { Destination, AvoidCircle, Interaction, WithinRange }
internal enum WaterLeg { None, Dive, Surface, Underwater }

internal readonly record struct RouteRequest(Vector3 From, Vector3 To, bool Flying, float Range,
    Vector3? AvoidCenter, float AvoidRadius, uint ExitRangeId, bool Interaction)
{
    internal bool AirborneStart { get; init; }
    internal bool Precise { get; init; }
    internal bool ApproachGate { get; init; }
    /// <summary>Where this move got stuck in the air or under water.</summary>
    internal StuckWall? StuckArea { get; init; }
    internal float InteractionHeight { get; init; } = 4f;
    internal WalkGoal Goal => AvoidRadius > 0 && AvoidCenter.HasValue ? WalkGoal.AvoidCircle
        : Interaction ? WalkGoal.Interaction
        : Range > 0 ? WalkGoal.WithinRange
        : WalkGoal.Destination;

    internal WaterLeg Water(DiveRanges? ranges, bool hasVolume)
    {
        if (ranges is not { Count: > 0 }) return WaterLeg.None;

        if (Flying)
        {
            if (ExitRangeId != 0 || !(AvoidRadius <= 0)) return WaterLeg.None;
        }
        else if (!hasVolume || Goal != WalkGoal.Destination || !(Range <= 0))
            return WaterLeg.None;

        bool start = ranges.Divable(From);
        bool end = ranges.Divable(To);
        if (start != end && ranges.IsSubmergedLand(start ? To : From))
            return WaterLeg.None;
        if (start != end) return end ? WaterLeg.Dive : WaterLeg.Surface;
        return start ? WaterLeg.Underwater : WaterLeg.None;
    }
}
