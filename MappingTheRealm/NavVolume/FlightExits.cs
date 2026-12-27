using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace MappingTheRealm.Navigation.NavVolume;

internal sealed class FlightExits
{
    internal const float Reach = 2.5f;
    /// <summary>Room to keep from the exits that a flight does not use, for the body and for turns that go wide.</summary>
    private const float Margin = 0.75f;
    private readonly ExitBox[] wide;
    private readonly (ExitBox Box, ulong PortalVoxel)[] entries;
    private readonly FlightBoundsBatch[] barriers;
    private readonly FlightBoundsBatch[] portals = [];

    internal bool HasPortals => portals.Length != 0;
    internal ref readonly (ExitBox Box, ulong PortalVoxel) this[int index] => ref entries[index];

    internal FlightExits(VoxelMap volume, IReadOnlyList<ExitBox>? exits, Action<TraceLevel, string> report)
    {
        int count = exits?.Count ?? 0;
        const int width = FlightBoundsBatch.Width;
        entries = count == 0 ? [] : new (ExitBox, ulong)[count];
        wide = count == 0 ? [] : new ExitBox[count];
        barriers = count == 0 ? [] : new FlightBoundsBatch[(count + width - 1) / width];
        for (int i = 0; i < count; ++i)
        {
            var box = exits![i];
            var portal = box.Pop is { } pop ? VoxelSearch.FindNearestEmptyVoxel(volume, pop, new(5)) : VoxelMap.InvalidVoxel;
            entries[i] = (box, portal);
            // The way into a portal is part of a route.
            wide[i] = portal == VoxelMap.InvalidVoxel ? box.Grown(Margin) : box;
            barriers[i / width].Set(i % width, wide[i].Bounds.Min, wide[i].Bounds.Max);
            if (portal == VoxelMap.InvalidVoxel)
            {
                if (box.Pop != null)
                    report(TraceLevel.Warning, $"Exit {box.Id:X}: no empty voxel at its pop point {box.Pop}, the box is a wall");
                continue;
            }

            if (!HasPortals) portals = new FlightBoundsBatch[barriers.Length];
            portals[i / width].Set(i % width, box.Bounds.Min - new Vector3(Reach), box.Bounds.Max + new Vector3(Reach));
        }
    }

    internal FlightBoundsBatch.Matches Nearby(Vector3 position) => new(portals, position, position);

    internal int Holding(Vector3 position)
    {
        foreach (int i in Nearby(position))
            if (entries[i].Box.Contains(position)) return i;
        return -1;
    }

    /// <param name="margin">Whether to keep some room as well. Not from an exit that the flight starts or ends right next to.</param>
    internal int FirstHit(Vector3 a, Vector3 b, Vector3 goal, bool endInside, bool margin, out float t0, out float t1)
    {
        (t0, t1) = (float.MaxValue, 0f);
        int hit = -1;
        if (entries.Length == 0) return hit;

        foreach (int i in new FlightBoundsBatch.Matches(barriers, Vector3.Min(a, b), Vector3.Max(a, b)))
        {
            ref readonly var box = ref entries[i].Box;
            if (margin && !wide[i].Contains(a) && !wide[i].Contains(goal)) box = ref wide[i];
            if (box.Enters(a, b, out var enter, out var leave) && enter < t0 &&
                !box.Contains(goal) && !(endInside && box.Contains(b)))
                (hit, t0, t1) = (i, enter, leave);
        }
        return hit;
    }
}
