using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.Navigation.Terrain;
using MappingTheRealm.Runtime;
using MappingTheRealm.Scene;
using MappingTheRealm.Transfers;
using Xunit;

namespace MappingTheRealm.Tests;

/// <summary>Jumps with room for error, and the speed that they are planned for.</summary>
public class JumpAccuracyTests
{
    private const float Rate = 30;

    private static (float Risk, JumpPlan? Plan) Jump(float gap, float depth, float? inside = null)
    {
        var soup = new CollisionSoup.Builder();
        foreach (var (from, to) in new[] { (10f, 20f), (20 + gap, 20 + gap + depth) })
        {
            var mesh = AnalyticMeshes.Create(InstanceKind.Box, Matrix4x4.CreateScale(10, 0.5f, (to - from) / 2) *
                Matrix4x4.CreateTranslation(20, -0.5f, (from + to) / 2));
            foreach (var t in mesh.Triangles)
                soup.Add(mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C], 0x2000, 0, TriangleFlags.OneSided | TriangleFlags.Analytic);
        }
        var built = soup.Build(TestScene.Body);
        var generator = new TransferGenerator(new BodyQueries(built, new CollisionBvh(built), TestScene.Body), TestScene.Body, new JumpPhysics());
        Vector3 takeoff = new(20, 0, 20), landing = new(20, 0, 20 + gap + (inside ?? depth / 2));
        var plan = generator.Fit(TransferKind.Jump, 0, takeoff, landing, new(0, 1), [Rate]);
        return (plan?.Risk ?? 1, plan);
    }

    [Fact]
    public void AWideLandingIsNoRisk()
    {
        var (risk, plan) = Jump(2.5f, 6);
        Assert.NotNull(plan);
        Assert.Equal(0, risk);
    }

    [Fact]
    public void ALandingItBarelyReachesIsRisky()
    {
        // The farthest gap that still works when everything is exactly right.
        for (var gap = 5.5f; gap > 3; gap -= 0.1f)
            if (Jump(gap, 1.2f) is ({ } risk, not null))
            {
                Assert.True(risk > 0);
                return;
            }
        Assert.Fail("No jump works.");
    }

    [Fact]
    public void ABareEdgeIsNoSafeLanding()
    {
        // Running on level ground, it comes down on the floor up to a gap of 4.5. After that, only the edge catches it.
        foreach (var gap in new[] { 3.9f, 4.1f, 4.3f }) Assert.Equal(0, Jump(gap, 6, -0.2f).Risk);
        foreach (var gap in new[] { 4.6f, 4.8f, 5 }) Assert.True(Jump(gap, 6, -0.2f) is ({ } risk, not null) && risk > TransferGenerator.Risky);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    public void ARiskyJumpIsKeptWhenNothingElseFits(int others)
    {
        var tested = false;
        for (var gap = 4.5f; gap < 5.4f && !tested; gap += 0.1f)
        {
            var scene = TestScene.WithGap(30, 30 + gap);
            var tile = scene.World.Tiles[0];
            var generator = new TransferGenerator(scene.Collision, TestScene.Body, new JumpPhysics());
            float[] rates = [30, 60];
            long At(Vector3 point) => scene.Locator.Locate(point, 0.3f);
            var takeoff = new Vector3(32, 0, 30 + gap / 2);
            while (At(takeoff) == PolyRef.None) takeoff.Z -= 0.05f;
            for (var reach = 1.5f; reach < 6 && !tested; reach += 0.1f)
            {
                var landing = takeoff + new Vector3(0, 0, reach);
                if (landing.Z < 30 + gap || At(landing) == PolyRef.None ||
                    generator.Fit(TransferKind.Jump, 0, takeoff, landing, new(0, 1), rates) is not { Risk: > 0 }) continue;
                tested = true;
                List<(int, Vector3, Vector3, int, int, Vector2, TransferKind, float, float)> jumps = [];
                void Add(Vector3 from, Vector3 to, float cost) =>
                    jumps.Add((PolyRef.Poly(At(from)), from, to, tile.Id, PolyRef.Poly(At(to)), new(0, 1), TransferKind.Jump, cost, 0));
                Add(takeoff, landing, reach + 2);
                // Much too far to work.
                for (var i = 1; i <= others; i++)
                    Add(takeoff + new Vector3(0.05f * i, 0, 0), takeoff + new Vector3(0.05f * i, 0, gap + 5), gap + 8);
                var builder = new WorldBuilder(TestScene.Settings.SeamHeightTolerance);
                builder.Add([((0, 0), tile.WithTransfers(TileTransfers.Group(tile.PolyCount, jumps)))]);
                Vector3 a = new(32, 0, 20), b = new(32, 0, 45 + gap);
                var route = GroundRoutes.FindValidated(builder.World!, _ => scene.Collision, TestScene.Body, new JumpPhysics(),
                    a, builder.Locator!.Locate(a), b, builder.Locator!.Locate(b), rates, default);
                Assert.True(route.Path.Found);
                Assert.Empty(route.UnvalidatedTransfers);
            }
        }
        Assert.True(tested);
    }

    private static float Run(SpeedWatch watch, float speed, float seconds, bool running = true)
    {
        var at = 0f;
        for (var t = 0f; t < seconds; t += 1 / Rate)
            watch.Observe(new(at += speed / Rate, 0, 0), 1 / Rate, running);
        return watch.RunSpeed;
    }

    [Fact]
    public void MeasuresAFasterRunAndNoticesItsEnd()
    {
        var watch = new SpeedWatch();
        Assert.Equal(6, Run(watch, 6, 3));
        Assert.Equal(7.2f, Run(watch, 7.2f, 2), 0.1);
        Assert.Equal(6, Run(watch, 6, 2));
    }

    [Fact]
    public void IgnoresWhatIsNoRunning()
    {
        var watch = new SpeedWatch();
        Assert.Equal(6, Run(watch, 7.2f, 5, running: false));
        // A dash is over before it counts, and walls only make it slower.
        Assert.Equal(6, Run(watch, 7.5f, 0.5f));
        Assert.Equal(6, Run(watch, 3, 5));
        Assert.Equal(6, Run(watch, 20, 5));
    }

    [Fact]
    public void WindingWaysDoNotChangeTheSpeed()
    {
        var watch = new SpeedWatch();
        for (var t = 0f; t < 10; t += 1 / Rate)
            watch.Observe(new(2 * MathF.Cos(3.5f * t), 0, 2 * MathF.Sin(3.5f * t)), 1 / Rate, true);
        Assert.Equal(6, watch.RunSpeed);
    }
}
