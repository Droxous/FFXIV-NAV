using System.Numerics;
using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class FlyOutTests
{
    private const float Frame = 1 / 60f;

    /// <summary>As much of the game as mounting, flying and landing needs.</summary>
    private sealed class Game
    {
        internal float CastSeconds = 1, InterruptedUntil, Height, Clock;
        internal bool Mounted, Refuses, Steered, Allowed = true, NothingBelow;
        internal int MountsUsed;
        private float casting;

        /// <returns>What it ended with, and after how many seconds.</returns>
        internal (FlyOutStep Step, float Seconds) Run(FlyOut way, Action<Game>? every = null)
        {
            for (var t = 0f; t < 60; t += Frame, Clock += Frame)
            {
                every?.Invoke(this);
                if (casting > 0 && (casting -= Frame) <= 0) Mounted = Clock >= InterruptedUntil;
                var step = way.Next(new(Mounted, Height > 0, casting > 0, Allowed, Steered), Frame);
                switch (step)
                {
                    case FlyOutStep.Mount:
                        MountsUsed++;
                        Assert.False(casting > 0 || Mounted);
                        if (!Refuses) casting = CastSeconds;
                        break;
                    case FlyOutStep.Descend: if (!NothingBelow) Height = MathF.Max(0, Height - 6 * Frame); break;
                    case FlyOutStep.Wait: break;
                    default: return (step, t);
                }
            }
            return (FlyOutStep.Wait, 60);
        }
    }

    [Fact]
    public void Mounts_and_flies_then_lands_and_goes_on()
    {
        var game = new Game();
        var way = new FlyOut(new(1, 2, 3));
        var (step, seconds) = game.Run(way);
        Assert.Equal(FlyOutStep.Fly, step);
        Assert.InRange(seconds, 0.9f, 1.2f);
        Assert.Equal((1, new Vector3(1, 2, 3), false), (game.MountsUsed, way.Landing, way.Past));

        game.Height = 9;
        way = new(default, arrived: true);
        (step, seconds) = game.Run(way);
        Assert.Equal((FlyOutStep.GoOn, true, 0f), (step, way.Past, game.Height));
        Assert.InRange(seconds, 1.4f, 1.7f);
    }

    [Fact]
    public void Tries_the_mount_again_when_something_interrupts_it()
    {
        var game = new Game { InterruptedUntil = 3 };
        Assert.Equal(FlyOutStep.Fly, game.Run(new(default)).Step);
        Assert.InRange(game.MountsUsed, 2, 3);
    }

    [Fact]
    public void Goes_on_without_a_flight_when_it_cannot_mount_or_land()
    {
        var game = new Game { Refuses = true };
        var (step, seconds) = game.Run(new(default));
        Assert.Equal(FlyOutStep.GoOn, step);
        Assert.InRange(seconds, FlyOut.MountTimeout - 0.1f, FlyOut.MountTimeout + 0.1f);
        Assert.InRange(game.MountsUsed, 3, 5);

        // A fight begins while it waits for the mount.
        (step, seconds) = new Game { Refuses = true }.Run(new(default), g => g.Allowed = g.Clock < 1);
        Assert.Equal(FlyOutStep.GoOn, step);
        Assert.InRange(seconds, 0.9f, 1.1f);

        (step, seconds) = new Game { Mounted = true, Height = 5, NothingBelow = true }.Run(new(default, true));
        Assert.Equal(FlyOutStep.GoOn, step);
        Assert.InRange(seconds, FlyOut.LandingTimeout - 0.1f, FlyOut.LandingTimeout + 0.1f);
    }

    [Fact]
    public void Stops_when_someone_steers()
    {
        Assert.Equal(FlyOutStep.Stop, new Game { CastSeconds = 5 }.Run(new(default), g => g.Steered = g.Clock > 0.5f).Step);
        Assert.Equal(FlyOutStep.Stop, new Game { Height = 5, Steered = true }.Run(new(default, true)).Step);
    }

    [Fact]
    public async Task Lands_at_the_last_point_that_a_flight_reaches_and_walks_from_there()
    {
        // The goal at 0 is in a building that ends at 10. On the balcony at 12 there is another floor, and from 14 there is no way on foot.
        Vector3[] way = [.. new[] { 0f, 5, 9, 12, 14, 18, 25 }.Select(x => new Vector3(x, 0, 0))];
        var flown = new List<float>();
        async Task<LandAndWalk?> Find(float roofUntil) => await LandAndWalk.FirstAsync(way,
            p => Task.FromResult<Vector3?>(p.X == 5 ? null : p with { Y = p.X == 12 ? 4 : 0.1f }),
            p =>
            {
                flown.Add(p.X);
                return Task.FromResult<float?>(p.X < roofUntil ? null : 100 - p.X);
            },
            p => Task.FromResult<float?>(p.X == 14 ? null : p.X == 18 ? float.NaN : p.X + 1));
        Assert.Equal(new LandAndWalk(new(25, 0.1f, 0), 75, 26), await Find(10));
        Assert.Equal([0, 9, 14, 18, 25], flown);
        Assert.Equal(new LandAndWalk(new(9, 0.1f, 0), 91, 10), await Find(8));
        Assert.Null(await Find(30));
    }
}
