using System.Numerics;
using MappingTheRealm.Runtime;

namespace MappingTheRealm.Ground;

/// <summary>
/// Feels its way along something that the map does not know, until it is past it. It leans against the obstacle a little,
/// turns towards it where the character moves freely, and away from it where the character does not move.
/// </summary>
/// <param name="contact">Where the character got stuck.</param>
/// <param name="heading">Horizontal direction it was trying to go.</param>
/// <param name="side">1 to keep the obstacle on one hand, -1 for the other one.</param>
/// <param name="allowed">Whether it may walk straight from one point to another.</param>
public sealed class OutlineWalk(PointLocator locator, Vector3 contact, Vector2 heading, int side, Func<Vector3, Vector3, bool>? allowed = null)
{
    public enum End { No, Past, Failed }

    private const float Sample = 0.1f;
    private const float Lean = 25;
    private const float TurnIn = 30;
    private const float TurnOut = 40;
    private const float Past = 1.25f;
    private const float Passing = 35;
    private const float Farthest = 25;
    private const float Longest = 9;
    private const float Deepest = 7;
    private const float Reach = 0.8f;
    private const float Aim = 3;
    private const float Touch = 0.5f;
    private const float Apart = 1.8f;
    private const float Climb = 0.8f;

    private readonly Vector2 ahead = Vector2.Normalize(heading);
    private readonly List<Vector3> outline = [];
    // The direction it wants to go, as degrees from the first heading towards the free side.
    private float turned = 90;
    private readonly Vector3 contact = contact;
    private Vector3 from = contact;
    private float waited, seconds, walked, speed;
    private int still;
    private bool looked;

    public End Ended { get; private set; }
    public int Hand => side;
    /// <summary>Points of the obstacle that it touched.</summary>
    public IReadOnlyList<Vector3> Outline => outline;

    /// <summary>
    /// What a route should keep away from. Once there is a known way past the obstacle, that is also as much and a little more
    /// on the other hand, where nobody has looked. Otherwise the next route would try there, because it looks shorter.
    /// </summary>
    public IReadOnlyList<Vector3> Avoid
    {
        get
        {
            if (Ended != End.Past) return outline;
            var across = Direction(90);
            var wide = outline.Count == 0 ? 0 : outline.Max(p => Vector3.Dot(p - contact, across));
            var avoid = new List<Vector3>(outline);
            for (var far = Apart; far < wide * 1.3f + 1; far += Apart)
            {
                var point = contact + new Vector3(ahead.X, 0, ahead.Y) * Touch - across * far;
                // The map knows what is there, and maybe a door behind it.
                if (locator.Locate(point, Climb) == PolyRef.None) break;
                avoid.Add(point);
            }
            return avoid;
        }
    }

    /// <returns>Where to walk, or null once it ended.</returns>
    public Vector3? Next(Vector3 position, float elapsed)
    {
        if (Ended != End.No) return null;
        elapsed = Math.Clamp(elapsed, 0, Sample);
        seconds += elapsed;
        if ((waited += elapsed) < Sample && looked) return position + Direction(turned) * Aim;
        if (looked) Feel(position);
        looked = true;
        if (Ended != End.No) return null;
        // Never off the walkable area, and never where a route may not go.
        for (var tries = 0; !Free(position, Direction(turned)); tries++)
        {
            if (tries * TurnOut >= 360) return Finish(End.Failed);
            turned += TurnOut;
        }
        return turned > 300 ? Finish(End.Failed) : position + Direction(turned) * Aim;
    }

    private Vector3? Finish(End end)
    {
        Ended = end;
        return null;
    }

    private void Feel(Vector3 position)
    {
        var moved = new Vector2(position.X - from.X, position.Z - from.Z);
        var pace = moved.Length() / waited;
        speed = MathF.Max(speed, pace);
        walked += moved.Length();
        (from, waited) = (position, 0);
        var direction = Direction(turned);
        if (pace < MathF.Max(1, speed * 0.3f))
        {
            Touched(position, direction);
            // The first moments it only gets going.
            if (++still >= 2) turned += TurnOut;
        }
        else
        {
            still = 0;
            var way = Vector2.Normalize(moved);
            var off = MathF.Acos(Math.Clamp(way.X * direction.X + way.Y * direction.Z, -1, 1)) * 180 / MathF.PI;
            if (off > Lean / 3)
            {
                // It slides along.
                Touched(position, direction);
                turned = Degrees(way) - Lean;
            }
            else turned -= TurnIn;
            turned = MathF.Max(turned, 0);
            if (off <= Lean / 3 && turned < 60 && Vector2.Dot(new(position.X - contact.X, position.Z - contact.Z), ahead) >= Past) Ended = End.Past;
        }
        // Far back it follows something else, such as the wall of the corridor.
        var behind = -Vector2.Dot(new(position.X - contact.X, position.Z - contact.Z), ahead);
        if (Ended == End.No && (walked > Farthest || seconds > Longest || behind > Deepest)) Ended = End.Failed;
    }

    // The direction it moved, as close as possible to the one it wanted, since a full turn is not the same as none.
    private float Degrees(Vector2 way)
    {
        var angle = MathF.Atan2(ahead.X * way.Y - ahead.Y * way.X, Vector2.Dot(ahead, way)) * 180 / MathF.PI * side;
        while (angle < turned - 180) angle += 360;
        while (angle > turned + 180) angle -= 360;
        return angle;
    }

    private void Touched(Vector3 position, Vector3 direction)
    {
        // On the way past it. Avoiding that would close the gap it just went through.
        if (turned < Passing) return;
        var point = position + direction * Touch;
        if (outline.Count == 0 || WalkedTrail.Horizontal(outline[^1], point) >= Apart) outline.Add(point);
    }

    private Vector3 Direction(float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * side * MathF.PI / 180);
        return new(ahead.X * cos - ahead.Y * sin, 0, ahead.X * sin + ahead.Y * cos);
    }

    private bool Free(Vector3 position, Vector3 direction)
    {
        var next = position + direction * Reach;
        var poly = locator.Locate(next, Climb);
        return poly != PolyRef.None && allowed?.Invoke(position, next with { Y = locator.HeightAt(poly, next.X, next.Z) }) != false;
    }

    /// <summary>The hand on which there is more free ground, straight across the way it was going.</summary>
    /// <param name="goal">Decides when both have about the same.</param>
    public static int Side(PointLocator locator, Vector3 contact, Vector2 heading, Vector3 goal)
    {
        ArgumentNullException.ThrowIfNull(locator);
        heading = Vector2.Normalize(heading);
        var across = new Vector3(-heading.Y, 0, heading.X);
        var (left, right) = (Room(-1), Room(1));
        if (MathF.Abs(left - right) > 2) return right > left ? 1 : -1;
        return Vector3.Dot(goal - contact, across) >= 0 ? 1 : -1;

        float Room(int hand)
        {
            var (at, room) = (contact, 0f);
            for (; room < 10; room += 0.5f)
            {
                var next = contact + across * (hand * (room + 0.5f));
                var poly = locator.Locate(next with { Y = at.Y }, 0.5f);
                if (poly == PolyRef.None) break;
                at = next with { Y = locator.HeightAt(poly, next.X, next.Z) };
            }
            return room;
        }
    }
}
