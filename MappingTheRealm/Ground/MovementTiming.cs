using System;

namespace MappingTheRealm.Navigation.Terrain;

internal enum SprintDecision { Ready, Wait, Activate, Failed }

internal struct SprintWait
{
    private float elapsed;
    private float? activation;
    internal readonly bool Waiting => elapsed > 0 || activation.HasValue;

    internal SprintDecision Update(bool active, bool ready, float cooldown, float seconds)
    {
        if (active)
        {
            this = default;
            return SprintDecision.Ready;
        }
        elapsed += seconds;
        if (activation is { } pressed)
            return elapsed - pressed < 2.5f ? SprintDecision.Wait : SprintDecision.Failed;
        if (ready)
        {
            activation = elapsed;
            return SprintDecision.Activate;
        }
        if (cooldown > 0) lastCooldown = elapsed;
        return elapsed < 65f && elapsed - lastCooldown < 2.5f ? SprintDecision.Wait : SprintDecision.Failed;
    }

    private float lastCooldown;
}

internal enum SlowDownStep { None, TurnOff, Stop }

/// <summary>
/// A jump cannot be steered or slowed down in the air, so one planned for normal speed goes too far while sprinting.
/// Turns Sprint off on the way to its takeoff, and waits there when that did not work.
/// </summary>
internal struct SlowDown
{
    internal const float StopDistance = 4f;
    private const float Repeat = 0.5f;
    private const float Longest = 25f;
    private float elapsed, stopped, asked;
    internal readonly bool Waiting => stopped > 0;

    /// <param name="tooFast">Whether it sprints toward a jump that was planned without it.</param>
    /// <param name="distance">How far the takeoff is away.</param>
    internal SlowDownStep Update(bool tooFast, float distance, float seconds)
    {
        if (!tooFast)
        {
            this = default;
            return SlowDownStep.None;
        }
        var ask = elapsed == 0 || elapsed - asked >= Repeat;
        if (ask) asked = elapsed;
        elapsed += seconds;
        // Sprint never lasts this long. Rather a jump that goes too far than waiting forever.
        if (stopped > Longest) return SlowDownStep.None;
        if (ask) return SlowDownStep.TurnOff;
        if (distance > StopDistance) return SlowDownStep.None;
        stopped += seconds;
        return SlowDownStep.Stop;
    }
}

public static class GroundMovementMath
{
    public static double NextMeanDelta(double mean, double delta) =>
        delta is > 0.002 and < 0.2 ? mean <= 0 ? delta : mean * 0.97 + delta * 0.03 : mean;

    public static float[] Rates(float frameRate) => frameRate is > 10 and < 400 ? [frameRate] : [30, 36, 60, 90];

    public static float RunSpeed(bool sprint) => sprint ? 7.8f : 6f;
}

public sealed class FrameTimeRing
{
    internal const int RefitSamples = 64;
    private readonly float[] frames = new float[256];
    private int next;
    public int Count { get; private set; }

    public void Add(float dt)
    {
        if (dt is not (> 0.002f and < 0.2f))
            return;
        frames[next] = dt;
        if (++next == frames.Length)
            next = 0;
        if (Count < frames.Length)
            Count++;
    }

    internal float[]? SnapshotForRefit() => Count < RefitSamples ? null : Snapshot();

    public float[] Snapshot()
    {
        var result = new float[Count];
        int tail = result.Length - next;
        frames.AsSpan(frames.Length - tail, tail).CopyTo(result);
        frames.AsSpan(0, next).CopyTo(result.AsSpan(tail));
        return result;
    }
}
