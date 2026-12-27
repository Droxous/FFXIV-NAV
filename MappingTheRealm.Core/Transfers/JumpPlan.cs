using System.Numerics;
using MappingTheRealm.Ground;

namespace MappingTheRealm.Transfers;

public readonly record struct JumpPlan(TransferKind Kind, float Rest, float LandingError, Vector2 Direction, bool Sprint = false, float WalkOffDrop = 0)
{
    public float? StandingDistance { get; init; }
    public float WalkInput { get; init; } = 1;
    public bool RunOff { get; init; }
    public bool LedgeJump { get; init; }
    public bool Slide { get; init; }
    /// <summary>The part of slightly inaccurate tries that miss the landing, from 0 to 1.</summary>
    public float Risk { get; init; }
    /// <summary>The running speed that it was planned for, 0 when it does not matter.</summary>
    public float Speed { get; init; }
}
