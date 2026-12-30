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
    private readonly Block[] floors;
    /// <summary>Off for the routes as the original plans them.</summary>
    public bool MakeRoom { get; init; } = true;

    public TestScene(Block[] walls, params Block[] unseen) : this([new(2, 62, 2, 62)], walls, unseen, false) { }

    /// <summary>
    /// A lower and an upper floor, joined by stairs with steps of 0.3 and by a ramp next to them. A wall keeps them apart elsewhere.
    /// </summary>
    public static TestScene WithStairs(bool makeRoom = true)
    {
        var soup = new CollisionSoup.Builder();
        Add(soup, new(2, 62, 2, 30), -1, 0);
        Add(soup, new(2, 62, 35, 62), -1, 3);
        for (var i = 0; i < 10; i++) Add(soup, new(10, 14, 30 + i * 0.5f, 35), -1, 0.3f * (i + 1));
        var (length, angle) = (MathF.Sqrt(5 * 5 + 3 * 3), MathF.Atan2(3, 5));
        Add(soup, Matrix4x4.CreateScale(2, 0.5f, length / 2) * Matrix4x4.CreateTranslation(0, -0.5f, 0) *
            Matrix4x4.CreateRotationX(-angle) * Matrix4x4.CreateTranslation(42, 1.5f, 32.5f));
        var built = soup.Build(Body);
        return new(new BodyQueries(built, new CollisionBvh(built), Body)) { MakeRoom = makeRoom };
    }

    /// <summary>An upper floor that ends in a cliff, with a ramp down to the lower floor at x 54 to 58, or without one.</summary>
    public static TestScene WithCliff(float height, bool ramp)
    {
        var soup = new CollisionSoup.Builder();
        Add(soup, new(2, 62, 2, 30), -1, height);
        Add(soup, new(2, 62, 30, 62), -1, 0);
        var length = height * 1.25f;
        if (ramp)
            Add(soup, Matrix4x4.CreateScale(2, 0.5f, MathF.Sqrt(length * length + height * height) / 2) *
                Matrix4x4.CreateTranslation(0, -0.5f, 0) * Matrix4x4.CreateRotationX(MathF.Atan2(height, length)) *
                Matrix4x4.CreateTranslation(56, height / 2, 30 + length / 2));
        var built = soup.Build(Body);
        return new(new BodyQueries(built, new CollisionBvh(built), Body), jumps: true, height + 5);
    }

    public static readonly Vector3 Place = new(32, 0, 32);

    /// <summary>A place as a problem report has it, with the place itself at <see cref="Place"/>.</summary>
    public static TestScene FromReport(string ground)
    {
        var soup = new CollisionSoup.Builder();
        soup.AddRange(Surroundings.Read(ground, Place));
        var built = soup.Build(Body);
        return new(new BodyQueries(built, new CollisionBvh(built), Body), bottom: -Surroundings.Below - 1, top: Surroundings.Above + 1) { real = true };
    }

    // Moves against the triangles instead of the blocks.
    private bool real;

    private TestScene(BodyQueries queries, bool jumps = false, float top = 8, float bottom = -2)
    {
        (solid, floors, Collision) = ([], [], queries);
        var world = new WorldBuilder(Settings.SeamHeightTolerance);
        var tile = new TileBuilder(queries, Body, Settings).Build(0, 0, bottom, top).Tile!;
        if (jumps)
            tile = tile.WithTransfers(new TransferGenerator(queries, Body, new JumpPhysics())
                .GenerateNormal(tile, [], Settings.SeamHeightTolerance, default).Normal);
        world.Add([((0, 0), tile)]);
        (World, Locator) = (world.World!, world.Locator!);
    }

    /// <summary>Several floors next to each other, with drops at their outer edges.</summary>
    public static TestScene WithFloors(bool makeRoom, params Block[] floors) => new(floors, [], [], false) { MakeRoom = makeRoom };

    /// <summary>A floor of 60 by 124 that the navmesh stores in two tiles.</summary>
    public static TestScene AcrossTiles(params Block[] walls) => new([new(2, 126, 2, 62)], walls, [], false, 2);

    /// <summary>Two floors with a gap that can only be crossed by jumping.</summary>
    public static TestScene WithGap(float z0, float z1) => new([new(2, 62, 2, z0), new(2, 62, z1, 62)], [], [], true);

    private TestScene(Block[] floors, Block[] walls, Block[] unseen, bool jumps, int tiles = 1)
    {
        solid = [.. walls, .. unseen];
        this.floors = floors;
        var queries = Queries(floors, walls);
        var tile = new TileBuilder(queries, Body, Settings).Build(0, 0, -2, 6).Tile!;
        if (jumps)
            tile = tile.WithTransfers(new TransferGenerator(queries, Body, new JumpPhysics())
                .GenerateNormal(tile, [], Settings.SeamHeightTolerance, default).Normal);
        var world = new WorldBuilder(Settings.SeamHeightTolerance);
        world.Add([.. Enumerable.Range(0, tiles).Select(x =>
            ((x, 0), x == 0 ? tile : new TileBuilder(queries, Body, Settings).Build(x, 0, -2, 6).Tile!))]);
        (World, Locator) = (world.World!, world.Locator!);
    }

    /// <summary>All of the scene, also what the navmesh does not know.</summary>
    public BodyQueries Collision { get => field ??= Queries(floors, solid); private init; }

    /// <summary>Distance between the body and the nearest wall.</summary>
    public float SpaceAt(Vector3 p) => solid.Min(b => Vector2.Distance(new(p.X, p.Z),
        new(Math.Clamp(p.X, b.X0, b.X1), Math.Clamp(p.Z, b.Z0, b.Z1)))) - Body.Radius;

    /// <summary>Distance to the nearest drop, up to 2 yalms.</summary>
    public float LedgeAt(Vector3 p)
    {
        for (var r = 0.02f; r < 2; r += 0.02f)
            for (var i = 0; i < 32; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / 32);
                var (x, z) = (p.X + r * cos, p.Z + r * sin);
                if (!floors.Any(b => x >= b.X0 && x <= b.X1 && z >= b.Z0 && z <= b.Z1)) return r;
            }
        return 2;
    }

    private static BodyQueries Queries(Block[] floors, Block[] walls)
    {
        var soup = new CollisionSoup.Builder();
        foreach (var floor in floors) Add(soup, floor, -1, 0);
        foreach (var wall in walls) Add(soup, wall, 0, 4);
        var built = soup.Build(Body);
        return new(built, new CollisionBvh(built), Body);
    }

    private static void Add(CollisionSoup.Builder soup, Block b, float y0, float y1) =>
        Add(soup, Matrix4x4.CreateScale((b.X1 - b.X0) / 2, (y1 - y0) / 2, (b.Z1 - b.Z0) / 2) *
            Matrix4x4.CreateTranslation((b.X0 + b.X1) / 2, (y0 + y1) / 2, (b.Z0 + b.Z1) / 2));

    private static void Add(CollisionSoup.Builder soup, Matrix4x4 box)
    {
        var mesh = AnalyticMeshes.Create(InstanceKind.Box, box);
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
        if (!path.Found) return null;
        var points = RouteClearance.Apply(path.Points, path.Transfers, locator, 0.2f);
        var transfers = path.Transfers;
        if (MakeRoom) RouteRoom.Widen(ref points, ref transfers, locator);
        return points;
    }

    public Vector3[]? Route(Vector3 from, Vector3 to, params StuckCircle[] circles) =>
        StuckDetour.Plan(World, Locator, circles, from, to, Settings.SeamHeightTolerance,
            (world, locator) => Route(world, locator, from, to), route => (route, false));

    /// <summary>Moves the character like the game does: it stops at solid things and slides along them.</summary>
    public Vector3 Move(Vector3 position, Vector3 step)
    {
        if (real) return MoveReal(position, step);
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

    private Vector3 MoveReal(Vector3 position, Vector3 step)
    {
        foreach (var degrees in (int[])[0, 20, -20, 45, -45, 70, -70, 85, -85])
        {
            var turn = degrees * MathF.PI / 180;
            var next = position + Vector3.Transform(step, Matrix4x4.CreateRotationY(turn)) * MathF.Cos(turn);
            if (!Collision.NearestSupport(next, 0.6f, out var height)) continue;
            next.Y = height;
            if (Collision.SweepClear(position, next, -0.02f)) return next;
        }
        return position;
    }
}

public sealed record WalkResult(bool Arrived, float Seconds, int TimesStuck, float LongestStandstill, Vector3 End);

/// <summary>Walks a route with the same recovery logic as the plugin, against the scene's real obstacles.</summary>
public static class Walker
{
    public static WalkResult Walk(TestScene scene, Vector3 from, Vector3 to, StuckSpots spots, long move = 1, float speed = 6,
        float limit = 120, bool recover = true, bool check = false, WaysOut? ways = null, bool farther = true, Func<StuckCircle[], Vector3[]?>? plan = null, bool outline = true)
    {
        const float dt = 1 / 60f;
        var now = new DateTime(2026, 1, 1);
        var trail = new WalkedTrail();
        var detector = new StuckDetector();
        BackWalk? back = null;
        OutlineWalk? along = null;
        var (position, stuck) = (from, 0);
        var (still, longest, anchor) = (0f, 0f, from);
        var steering = NewRoute();
        for (var t = 0f; t < limit; t += dt)
        {
            trail.Observe(position, dt, true);
            if (Vector3.Distance(position, anchor) > 1) (anchor, still) = (position, 0);
            else longest = MathF.Max(longest, still += dt);

            Vector2 direction;
            if (along != null)
            {
                if (along.Next(position, dt) is not { } target)
                {
                    spots.Trace(along.Avoid, along.Hand, along.Ended == OutlineWalk.End.Past);
                    along = null;
                    detector.Reset();
                    steering = NewRoute();
                    continue;
                }
                direction = Vector2.Normalize(new(target.X - position.X, target.Z - position.Z));
            }
            else if (back != null)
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
                    var known = spots.Hit(1, position, direction, move, now);
                    if (ways?.Stuck(1, position, false, now) == WayOut.Walk &&
                        StepAway.Out(scene.Locator, null, position, direction, ways.Tried(WayOut.Walk) - 1) is { } exit)
                    {
                        back = new([exit.Point]);
                        continue;
                    }
                    if (known is not { } distance) return new(false, t, stuck, longest, position);
                    if (outline && spots.SideToTry(OutlineWalk.Side(scene.Locator, position, direction, to)) is not 0 and var side)
                    {
                        along = new(scene.Locator, position, direction, side);
                        continue;
                    }
                    var way = trail.Back(position, distance);
                    if ((way.Count == 0 || Vector3.Distance(way[^1], position) < StepAway.Enough) &&
                        StepAway.Find(scene.Locator, null, position, direction) is { } free) way = [free];
                    if (farther && distance > StuckSpots.FirstBack && way.Count > 0 &&
                        StepAway.Farther(scene.Locator, null, position, way[^1], distance) is { } more) way.Add(more);
                    back = new(way);
                    continue;
                }
            }
            position = scene.Move(position, new Vector3(direction.X, 0, direction.Y) * speed * dt);
        }
        return new(false, limit, stuck, longest, position);

        Steering NewRoute()
        {
            var route = (plan != null ? plan(spots.Active(1, now)) : check
                ? RouteCheck.Plan(spots.Active(1, now), circles => scene.Route(position, to, circles), r => RouteCheck.FirstHit(position, r,
                    _ => true, scene.Locator, _ => scene.Collision, TimeSpan.MaxValue))
                : scene.Route(position, to, spots.Active(1, now))) ?? throw new InvalidOperationException("No route");
            // The follower restarts a leg instead of using this class's own stuck state.
            var next = new Steering(new SteeringSettings(StuckSeconds: float.MaxValue));
            next.SetRoute(route, 0.25f, position, 0);
            return next;
        }
    }
}
