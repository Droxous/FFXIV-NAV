using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>Goes straight over a small gap in the map, for which the map has no way.</summary>
public sealed class GapCrossing(Vector3 to)
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(4);
    /// <summary>It ends before the character counts as stuck, which would send it back and remember the place.</summary>
    public static readonly TimeSpan Standstill = TimeSpan.FromSeconds(1.5);
    /// <summary>More than that is no step any more, so it has to jump.</summary>
    public const float StepHeight = 0.5f;

    private static readonly TimeSpan Pressing = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan BetweenJumps = TimeSpan.FromSeconds(1);
    private const int MostJumps = 2;
    private const float Gain = 0.2f;
    // The goal is a little behind the edge.
    private const float Edge = 1.5f;
    private const float Near = 0.6f;

    public enum Step { Walk, Jump, Arrived, Failed }

    private DateTime? began;
    private DateTime gained;
    private float closest = float.PositiveInfinity;
    private DateTime lastJump;
    private int jumps;

    /// <summary>To be asked all the time while it walks.</summary>
    public Step Observe(Vector3 position, bool jumping, DateTime now)
    {
        if (began == null) began = gained = now;
        var left = Vector2.Distance(new(position.X, position.Z), new(to.X, to.Z));
        var level = MathF.Abs(position.Y - to.Y) <= Near;
        if (left <= Near && level && !jumping) return Step.Arrived;
        if (left <= closest - Gain) (closest, gained) = (left, now);
        if (now - began >= Limit || now - gained >= Standstill) return Step.Failed;
        if (jumping || jumps == MostJumps || to.Y - position.Y <= StepHeight || now - lastJump < BetweenJumps ||
            left > Edge && now - gained < Pressing) return Step.Walk;
        jumps++;
        lastJump = gained = now;
        return Step.Jump;
    }

    /// <summary>The gaps that a move has tried to cross.</summary>
    public sealed class Tries
    {
        /// <summary>For each gap.</summary>
        public const int Most = 2;
        /// <summary>For all of them together.</summary>
        public const int MostInAll = 6;
        private const float Same = 2;

        private readonly List<(Vector3 From, Vector3 To)> tried = [];

        public bool May(Vector3 from, Vector3 to) => tried.Count < MostInAll && tried.Count(gap =>
            Vector3.Distance(gap.From, from) <= Same && Vector3.Distance(gap.To, to) <= Same) < Most;

        public void Add(Vector3 from, Vector3 to) => tried.Add((from, to));
    }
}
