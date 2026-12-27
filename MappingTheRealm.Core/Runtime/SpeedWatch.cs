using System.Numerics;

namespace MappingTheRealm.Runtime;

/// <summary>
/// Measures how fast the character runs, for effects that make it faster than usual. A jump goes farther then, and it
/// cannot be steered in the air. Being slower is not measured, since corners and walls look the same.
/// </summary>
public sealed class SpeedWatch
{
    public const float Normal = 6f;
    // Slower than with Sprint, because everything from there on counts as sprinting.
    private const float Fastest = 7.7f;
    private const float Window = 0.3f;
    private const float Straight = 0.985f;
    private const float Tolerance = 1.05f;
    private const float Impossible = 9f;
    private const int Needed = 3;

    private Vector3? start;
    private Vector3 last;
    private float seconds, path, before;
    private int faster, normal;

    public float RunSpeed { get; private set; } = Normal;

    public void Reset()
    {
        Pause();
        RunSpeed = Normal;
    }

    /// <param name="running">Whether it moves on foot and on the ground, without Sprint or anything else that is known.</param>
    public void Observe(Vector3 position, float elapsed, bool running)
    {
        if (!running)
        {
            Pause();
            return;
        }
        if (start is not { } from)
        {
            (start, last, seconds, path) = (position, position, 0, 0);
            return;
        }
        seconds += elapsed;
        path += WalkedTrail.Horizontal(last, position);
        last = position;
        if (seconds < Window) return;

        var way = WalkedTrail.Horizontal(from, position);
        var speed = way / seconds;
        (start, seconds, path, var straight) = (position, 0, 0, way >= path * Straight);
        if (!straight || speed < Normal / Tolerance || speed > Impossible)
        {
            (faster, normal) = (0, 0);
            return;
        }
        if (speed <= Normal * Tolerance)
        {
            faster = 0;
            if (++normal >= 2) RunSpeed = Normal;
            return;
        }
        normal = 0;
        faster = faster > 0 && speed < before * Tolerance && before < speed * Tolerance ? faster + 1 : 1;
        before = speed;
        if (faster >= Needed) RunSpeed = MathF.Min(MathF.Round(speed, 1), Fastest);
    }

    private void Pause() => (start, faster, normal) = (null, 0, 0);
}
