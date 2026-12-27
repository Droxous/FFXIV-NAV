using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>A kind of enemy that attacked the character without being attacked first.</summary>
/// <param name="Reach">From how far away it noticed the character.</param>
/// <param name="Ignored">How often the character came that close since then without being attacked.</param>
public sealed record KnownEnemy(uint Id, int Attacks, int Ignored, float Reach, DateTime Last);

/// <summary>An enemy near the character.</summary>
/// <param name="Id">Its kind.</param>
/// <param name="Hunting">Whether it targets the character.</param>
public readonly record struct SeenEnemy(ulong Instance, uint Id, Vector3 Position, int Level, bool Hunting);

/// <summary>
/// Learns which kinds of enemies attack on their own and from how far, since the game data does not tell it.
/// </summary>
public sealed class EnemyMemory : IDisposable
{
    private const int Version = 1;
    private const int Most = 1000;
    // Enemies more than this many levels below the character leave it alone.
    private const int LevelsAbove = 10;
    private const float Nearest = 4, Farthest = 16, Margin = 2;
    private const float SameFloor = 8;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);
    private static readonly TimeSpan OwnFight = TimeSpan.FromSeconds(10);

    private sealed record Saved(int Version, KnownEnemy?[]? Enemies);
    private sealed class Track
    {
        internal float Distance = float.PositiveInfinity, Closest = float.PositiveInfinity;
        internal bool Hunting;
        internal DateTime Seen, Chosen = DateTime.MinValue;
    }

    private readonly SavedFile<Saved> file;
    private readonly Dictionary<uint, KnownEnemy> enemies = [];
    private readonly Dictionary<ulong, Track> tracks = [];
    private bool fighting;

    public int Count => enemies.Count;

    public EnemyMemory(string? file, DateTime now, Action<Exception>? report = null)
    {
        this.file = new(file, report);
        this.file.Load(saved =>
        {
            if (saved.Version != Version) return;
            foreach (var enemy in (saved.Enemies ?? []).OfType<KnownEnemy>())
                if (enemy.Id != 0 && float.IsFinite(enemy.Reach) && now - enemy.Last <= Lifetime)
                    enemies[enemy.Id] = enemy with { Attacks = Math.Max(1, enemy.Attacks), Last = TroubleMemory.NotLater(enemy.Last, now) };
        }, enemies.Clear);
    }

    public KnownEnemy? Find(uint id) => enemies.GetValueOrDefault(id);

    /// <summary>How much room to leave around an enemy, or null when it leaves the character alone as far as known.</summary>
    public float? Room(uint id, int level, int own) =>
        own - level <= LevelsAbove && enemies.TryGetValue(id, out var enemy) ? enemy.Reach + Margin : null;

    /// <summary>Watches the enemies nearby, a few times a second.</summary>
    /// <param name="noticeable">Whether they can attack it at all, so not while it flies.</param>
    /// <param name="target">What the character targets. It starts that fight itself.</param>
    /// <returns>The kind that just attacked on its own, if any.</returns>
    public uint? Observe(IReadOnlyList<SeenEnemy> seen, Vector3 position, int level, bool noticeable, bool inCombat, ulong target, DateTime now)
    {
        uint? attacker = null;
        var inFight = fighting;
        foreach (var enemy in seen)
        {
            if (!tracks.TryGetValue(enemy.Instance, out var track)) tracks[enemy.Instance] = track = new();
            var distance = Vector3.Distance(position, enemy.Position);
            if (enemy.Instance == target) track.Chosen = now;
            var before = track.Seen != default;
            // In a fight that already goes on it may only help another one.
            if (enemy.Hunting && !track.Hunting && before && !inFight && noticeable && attacker == null && now - track.Chosen > OwnFight)
            {
                attacker = enemy.Id;
                Attacked(enemy.Id, MathF.Min(track.Distance, distance), now);
            }
            if (enemy.Hunting || inCombat || !noticeable || level - enemy.Level > LevelsAbove || MathF.Abs(position.Y - enemy.Position.Y) > SameFloor)
                track.Closest = float.PositiveInfinity;
            else
            {
                track.Closest = MathF.Min(track.Closest, distance);
                if (enemies.TryGetValue(enemy.Id, out var known) && track.Closest < known.Reach * 0.6f && distance > known.Reach + 3)
                {
                    track.Closest = float.PositiveInfinity;
                    Ignored(known, now);
                }
            }
            (track.Distance, track.Hunting, track.Seen) = (distance, enemy.Hunting, now);
        }
        fighting = inCombat || seen.Any(e => e.Hunting);
        if (tracks.Count > seen.Count)
            foreach (var gone in tracks.Where(t => t.Value.Seen != now).Select(t => t.Key).ToArray()) tracks.Remove(gone);
        return attacker;
    }

    private void Attacked(uint id, float distance, DateTime now)
    {
        var reach = Math.Clamp(distance, Nearest, Farthest);
        enemies[id] = enemies.TryGetValue(id, out var known)
            ? known with { Attacks = known.Attacks + 1, Ignored = 0, Reach = MathF.Max(known.Reach, reach), Last = now }
            : new(id, 1, 0, reach, now);
        if (enemies.Count > Most) enemies.Remove(enemies.Values.MinBy(e => e.Last)!.Id);
        Save();
    }

    // It may have attacked for another reason. But many only look ahead, so one time is not enough.
    private void Ignored(KnownEnemy enemy, DateTime now)
    {
        if (enemy.Ignored + 1 >= 3 + 2 * enemy.Attacks) enemies.Remove(enemy.Id);
        else enemies[enemy.Id] = enemy with { Ignored = enemy.Ignored + 1 };
        Save();
    }

    private void Save() => file.Save(new(Version, [.. enemies.Values]));

    public void Dispose() => file.Dispose();
}
