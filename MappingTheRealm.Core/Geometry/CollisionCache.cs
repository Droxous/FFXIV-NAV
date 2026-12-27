namespace MappingTheRealm.Geometry;

/// <summary>Keeps the collision of the last few areas, because routes are often planned again in the same place.</summary>
/// <param name="version">Changes whenever the scene does, which makes everything kept so far worthless.</param>
public sealed class CollisionCache(Func<Aabb, BodyQueries?> load, Func<object?> version)
{
    private const int Most = 24;
    // A route planned a few steps later still finds its area.
    private const float Margin = 6f;

    private readonly Lock gate = new();
    private readonly LinkedList<(Aabb Area, BodyQueries Body)> kept = [];
    private object? keptFor;

    public BodyQueries? Get(Aabb area)
    {
        var current = version();
        lock (gate)
        {
            if (!Equals(current, keptFor)) kept.Clear();
            keptFor = current;
            for (var node = kept.First; node != null; node = node.Next)
            {
                var (min, max) = (node.Value.Area.Min, node.Value.Area.Max);
                if (min.X > area.Min.X || min.Y > area.Min.Y || min.Z > area.Min.Z ||
                    max.X < area.Max.X || max.Y < area.Max.Y || max.Z < area.Max.Z) continue;
                kept.Remove(node);
                kept.AddFirst(node);
                return node.Value.Body;
            }
        }
        var wide = area.Expand(Margin);
        if (load(wide) is not { } body) return null;
        lock (gate)
        {
            // The scene may have changed while it was loading.
            if (!Equals(current, keptFor) || !Equals(current, version())) return body;
            kept.AddFirst((wide, body));
            if (kept.Count > Most) kept.RemoveLast();
        }
        return body;
    }

    public void Clear()
    {
        lock (gate) kept.Clear();
    }
}
