using System.Numerics;
using MappingTheRealm.Ground;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Transfers;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>Judging where a jump onto something higher came down.</summary>
public class LandingTests
{
    private const float Frame = 1 / 33f;
    private static readonly Vector3 Takeoff = new(0, 0, 0);
    private static readonly Vector3 Landing = new(0, 1, 2);

    /// <summary>Jumps, comes down at the given place and then moves as told, until the controller has decided.</summary>
    private static (TransferFrame End, float Seconds) Land(Vector3 touchdown, Func<float, Vector3>? moves = null)
    {
        var controller = new GroundTransferController();
        var transfer = new GroundTransfer(TransferKind.StandingJump, new JumpPlan(TransferKind.StandingJump, 0, 0, new(0, 1)), Landing, 0, 0);
        TransferFrame Step(Vector3 position, bool jumping) => controller.Update(position, Frame, jumping, transfer, Takeoff, Landing, Landing);

        for (var i = 0; !controller.JumpPressed; i++)
        {
            Assert.True(i < 100);
            if (Step(Takeoff, false).Refit != null) controller.RefitDone(null);
        }
        for (var t = 0f; t < 0.6f; t += Frame) Step(Vector3.Lerp(Takeoff, touchdown, t / 0.6f) + Vector3.UnitY, true);
        for (var t = 0f; t < 3; t += Frame)
            if (Step(touchdown + (moves?.Invoke(t) ?? default), false) is { Active: false } end)
                return (end, t);
        throw new InvalidOperationException("It never decided.");
    }

    /// <summary>Does not get to where the run-up starts, and stands still for the given time.</summary>
    private static TransferFrame Hold(float seconds, bool waits)
    {
        var controller = new GroundTransferController { Waits = waits };
        var transfer = new GroundTransfer(TransferKind.Jump, new JumpPlan(TransferKind.Jump, 0, 0, new(0, 1)), Landing, 0, 0);
        TransferFrame step = default;
        for (var t = 0f; t < seconds; t += Frame)
            if ((step = controller.Update(new(0.6f, 0, -0.2f), Frame, false, transfer, Takeoff, Landing, Landing)).Outcome != TransferOutcome.None) break;
        return step;
    }

    [Fact]
    public void ABlockedRunUpEndsSoonUnlessItHasToWait()
    {
        Assert.Equal(TransferOutcome.Failed, Hold(2, waits: false).Outcome);
        Assert.Equal(TransferOutcome.None, Hold(2, waits: true).Outcome);
    }

    [Fact]
    public void OnThePointItLanded()
    {
        var (end, _) = Land(Landing);
        Assert.Equal(TransferOutcome.Landed, end.Outcome);
        Assert.NotEqual(GroundTransferController.Beside, end.Event);
    }

    // How far beside the landing it stood in three records of a problem report, where a good jump counted as failed.
    [Theory]
    [InlineData(0.3f, 0.3f)]
    [InlineData(0.3f, 0.5f)]
    [InlineData(0.6f, 1f)]
    public void StandingStillBesideIsNoFailure(float side, float behind)
    {
        var (end, seconds) = Land(Landing + new Vector3(side, 0, behind));
        Assert.Equal(TransferOutcome.Landed, end.Outcome);
        Assert.Equal(GroundTransferController.Beside, end.Event);
        Assert.InRange(seconds, 0, 0.6f);
    }

    [Fact]
    public void SlidingAwayFails()
    {
        var (end, _) = Land(Landing + new Vector3(0.5f, 0, 0.3f), t => new(t * 0.4f, 0, 0));
        Assert.Equal(TransferOutcome.Failed, end.Outcome);
        Assert.Equal("unstable landing", end.Event);
    }

    [Fact]
    public void SlidingBackDownFails()
    {
        var (end, _) = Land(Landing - new Vector3(0, 0, 0.5f), t => new(0, 0, -t));
        Assert.Equal(TransferOutcome.FellBack, end.Outcome);
    }

    [Fact]
    public void ComingBackFromBehindIsNoFailure()
    {
        var (end, _) = Land(Landing + new Vector3(0.5f, 0, 0.9f), t => new(0, 0, -MathF.Min(t, 0.3f)));
        Assert.Equal(TransferOutcome.Landed, end.Outcome);
    }
}
