using MappingTheRealm.Runtime;
using Xunit;

namespace MappingTheRealm.Tests;

public class CombatTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double seconds) => Start.AddSeconds(seconds);

    [Fact]
    public void A_step_waits_a_minute_for_a_fight_to_end()
    {
        var wait = new CombatWait();
        var s = 0.0;
        while (wait.Waits(true, At(s))) s += 0.05;
        Assert.InRange(s, 59.9, 60.2);
        wait.Reset();
        Assert.True(wait.Waits(true, At(s)));
    }

    [Fact]
    public void Fight_after_fight_does_not_make_it_wait_for_ever()
    {
        var wait = new CombatWait();
        var s = 0.0;
        for (; s < 600; s += 0.05)
            if (s % 20 < 15 && !wait.Waits(true, At(s))) break;
            else if (s % 20 >= 15) Assert.False(wait.Waits(false, At(s)));
        Assert.InRange(s, 75, 85);
    }

    [Fact]
    public void Nobody_mounts_during_a_fight()
    {
        var leg = new LegMount();
        Assert.Equal(MountChoice.Mount, leg.Choose(false, false, At(0)));
        Assert.Equal(MountChoice.Walk, leg.Choose(true, false, At(1)));
        Assert.Equal(MountChoice.Wait, leg.Choose(true, true, At(2)));
        Assert.Equal(MountChoice.Mount, leg.Choose(false, true, At(3)));
        var s = 4.0;
        while (leg.Choose(true, true, At(s)) == MountChoice.Wait) s += 0.1;
        Assert.InRange(s, 62, 66);
        Assert.Equal(MountChoice.Walk, leg.Choose(true, true, At(s + 1)));
    }

    [Fact]
    public void Mounts_again_after_the_fight_but_not_without_end()
    {
        var leg = new LegMount();
        var again = 0;
        for (var s = 0.0; s < 600; s += 0.1)
        {
            // Every 20 seconds a monster attacks for 10, and takes the mount away.
            var fight = s % 20 < 10;
            if (leg.Lost(!fight && s % 20 > 15, fight)) leg.Walks(1);
            if (leg.Again(fight, true, At(s)) is not { } movement) continue;
            Assert.Equal(1u, movement);
            Assert.InRange(s % 20, 11.9, 12.2);
            again++;
        }
        Assert.Equal(LegMount.MostTries, again);
    }

    [Fact]
    public void A_mount_left_on_purpose_is_not_lost()
    {
        var leg = new LegMount();
        Assert.False(leg.Lost(true, false));
        Assert.False(leg.Lost(false, false));
        Assert.Null(leg.Again(false, true, At(0)));
        Assert.Null(leg.Again(false, true, At(10)));
        Assert.True(leg.Lost(false, true));
        Assert.False(leg.Lost(false, true));
        leg.Walks(2);
        Assert.Null(leg.Again(false, false, At(20)));
        Assert.Equal(2u, leg.Again(false, true, At(23)));
    }
}
