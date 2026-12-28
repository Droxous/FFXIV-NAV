using System.Numerics;
using MappingTheRealm.Ground;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>The height of a point on the floor, which the navmesh only knows roughly where a slope or a step begins.</summary>
public class StandingHeightTests
{
    private static readonly TestScene Stairs = TestScene.WithStairs(); // and a ramp

    private static IEnumerable<Vector3> Floor(float x0, float x1, float z0, float z1)
    {
        var floors = new List<(long Poly, Vector3 Point)>();
        for (var x = x0; x < x1; x += 0.13f)
            for (var z = z0; z < z1; z += 0.07f)
            {
                floors.Clear();
                Stairs.Locator.Floors(new(x, 6, z), 0, floors);
                if (floors.Count > 0) yield return floors.MaxBy(f => f.Point.Y).Point;
            }
    }

    private static bool Off(Vector3 p) => Stairs.Collision.HighestSupport(p, TestScene.Body.StepHeight, out var ground) &&
        Stairs.Collision.Clear(p with { Y = ground }) && MathF.Abs(ground - p.Y) > 0.02f;

    [Fact]
    public void SlopesAndStepsAreExactAfterwards()
    {
        var (steps, ramp) = (Floor(9, 15, 28, 37), Floor(39, 45, 28, 37).ToArray());
        Assert.Contains(ramp, Off);
        Assert.DoesNotContain(steps.Concat(ramp).Select(p => StandingHeight.Correct(Stairs.Collision, p)), Off);
    }

    [Fact]
    public void EvenFloorStaysAsItIs() =>
        Assert.All(Floor(20, 30, 10, 14), p => Assert.Equal(p.Y, StandingHeight.Correct(Stairs.Collision, p).Y, 0.001f));

    [Fact]
    public void WithoutGroundNothingChanges()
    {
        var air = new Vector3(20, 5, 10);
        Assert.Equal(air, StandingHeight.Correct(Stairs.Collision, air));
    }
}
