using System.Numerics;
using MappingTheRealm.Geometry;
using MappingTheRealm.Ground;
using MappingTheRealm.Ground.Build;
using MappingTheRealm.Ground.Search;
using MappingTheRealm.Runtime;
using MappingTheRealm.Scene;
using MappingTheRealm.Transfers;

namespace MappingTheRealm.Tests;

public readonly record struct Block(float X0, float X1, float Z0, float Z1);

/// <summary>A flat 60 x 60 floor with walls, built into a real navmesh, plus obstacles the navmesh does not know.</summary>
public sealed class TestScene
{
    public static readonly BodyParams Body = new();
    public static readonly BuilderSettings Settings = new();
    public NavWorld World { get; }
    public PointLocator Locator { get; }
    private readonly Block[] solid;

    public TestScene(Block[] walls, params Block[] unseen) : this([new(2, 62, 2, 62)], walls, unseen, false) { }

    /// <summary>Two floors with a gap that can only be crossed by jumping.</summary>
    public static TestScene WithGap(float z0, float z1) => new([new(2, 62, 2, z0), new(2, 62, z1, 62)], [], [], true);

    private TestScene(Block[] floors, Block[] walls, Block[] unseen, bool jumps)
    {
        solid = [.. walls, .. unseen];
        var soup = new CollisionSoup.Builder();
        foreach (var floor in floors) Add(soup, floor, -1, 0);
        foreach (var wall in walls) Add(soup, wall, 0, 4);
        var built = soup.Build(Body);
        var queries = new BodyQueries(built, new CollisionBvh(built), Body);
        var tile = new TileBuilder(queries, Body, Settings).Build(0, 0, -2, 6).Tile!;
        if (jumps)
            tile = tile.WithTransfers(new TransferGenerator(queries, Body, new JumpPhysics())
                .GenerateNormal(tile, [], Settings.SeamHeightTolerance, default).Normal);
        var world = new WorldBuilder(Settings.SeamHeightTolerance);
        world.Add([((0, 0), tile)]);
        (World, Locator) = (world.World!, world.Locator!);
    }

    private static void Add(CollisionSoup.Builder soup, Block b, float y0, float y1)
    {
        var mesh = AnalyticMeshes.Create(InstanceKind.Box, Matrix4x4.CreateScale((b.X1 - b.X0) / 2, (y1 - y0) / 2, (b.Z1 - b.Z0) / 2) *
            Matrix4x4.CreateTranslation((b.X0 + b.X1) / 2, (y0 + y1) / 2, (b.Z0 + b.Z1) / 2));
        foreach (var t in mesh.Triangles)
            soup.Add(mesh.Vertices[t.A], mesh.Vertices[t.B], mesh.Vertices[t.C], 0x2000, 0, TriangleFlags.OneSided | TriangleFlags.Analytic);
    }

    public GroundPath Find(NavWorld world, PointLocator locator, Vector3 from, Vector3 to) =>
        new PolyanyaSearch(3000000).Find(world, from, locator.Locate(from), to, locator.Locate(to));

    public Vector3[]? Route(NavWorld world, PointLocator locator, Vector3 from, Vector3 to)
    {
        var (start, goal) = (locator.Locate(from), locator.Locate(to));
        if (start == PolyRef.None || goal == PolyRef.None) return null;
        var path = Find(world, locator, from, to);
        return path.Found ? RouteClearance.Apply(path.Points, path.Transfers, locator, 0.2f) : null;
    }

    public Vector3[]? Route(Vector3 from, Vector3 to, params StuckCircle[] circles) =>
        StuckDetour.Plan(World, Locator, circles, from, to, Settings.SeamHeightTolerance,
            (world, locator) => Route(world, locator, from, to), route => (route, false));

    /// <summary>Moves the character like the game does: it stops at solid things and slides along them.</summary>
    public Vector3 Move(Vector3 position, Vector3 step)
    {
        for (var part = 0; part < 4; part++)
        {
            position += step / 4;
            for (var pass = 0; pass < 4; pass++)
                foreach (var b in solid)
                {
                    var nearest = new Vector3(Math.Clamp(position.X, b.X0, b.X1), 0, Math.Clamp(position.Z, b.Z0, b.Z1));
                    var away = position - nearest;
                    var distance = away.Length();
                    if (distance < Body.Radius && distance > 1e-5f) position = nearest + away / distance * Body.Radius;
                }
        }
        return position;
    }
}

public sealed record WalkResult(bool Arrived, float Seconds, int TimesStuck, float LongestStandstill, Vector3 End);

/// <summary>Walks a route with the same recovery logic as the plugin, against the scene's real obstacles.</summary>
public static class Walker
{
    public static WalkResult Walk(TestScene scene, Vector3 from, Vector3 to, StuckSpots spots, long move = 1, float speed = 6,
        float limit = 120, bool recover = true)
    {
        const float dt = 1 / 60f;
        var now = new DateTime(2026, 1, 1);
        var trail = new WalkedTrail();
        var detector = new StuckDetector();
        BackWalk? back = null;
        var (position, stuck) = (from, 0);
        var (still, longest, anchor) = (0f, 0f, from);
        var steering = NewRoute();
        for (var t = 0f; t < limit; t += dt)
        {
            trail.Observe(position, dt, true);
            if (Vector3.Distance(position, anchor) > 1) (anchor, still) = (position, 0);
            else longest = MathF.Max(longest, still += dt);

            Vector2 direction;
            if (back != null)
            {
                if (back.Next(position, dt) is not { } target)
                {
                    back = null;
                    detector.Reset();
                    steering = NewRoute();
                    continue;
                }
                direction = Vector2.Normalize(new(target.X - position.X, target.Z - position.Z));
            }
            else
            {
                if (Vector3.Distance(position, to) < 0.25f) return new(true, t, stuck, longest, position);
                var output = steering.Update(position, t);
                direction = output.Direction;
                if (detector.Observe(steering.Remaining(position), dt))
                {
                    if (!recover) return new(false, t, 1, longest, position);
                    stuck++;
                    if (spots.Hit(1, position, direction, move, now) is not { } distance) return new(false, t, stuck, longest, position);
                    back = new(trail.Back(position, distance));
                    continue;
                }
            }
            position = scene.Move(position, new Vector3(direction.X, 0, direction.Y) * speed * dt);
        }
        return new(false, limit, stuck, longest, position);

        Steering NewRoute()
        {
            var route = scene.Route(position, to, spots.Active(1, now)) ?? throw new InvalidOperationException("No route");
            // The follower restarts a leg instead of using this class's own stuck state.
            var next = new Steering(new SteeringSettings(StuckSeconds: float.MaxValue));
            next.SetRoute(route, 0.25f, position, 0);
            return next;
        }
    }
}
