using MappingTheRealm.Navigation;
using Xunit;

namespace MappingTheRealm.Tests;

public sealed class UiLayoutTests
{
    [Theory]
    [InlineData("Punish", "Tireless")]
    [InlineData("Knight", "Tireless")]
    [InlineData("Dalamud", "Dalamud")]
    [InlineData("Pride", "Pride")]
    [InlineData("Custom", "Custom")]
    public void Only_the_original_themes_change_to_the_new_look(string before, string after)
    {
        var layout = new UiLayout { Version = 1, Theme = before };
        layout.Upgrade();
        Assert.Equal(after, layout.Theme);
    }

    [Fact]
    public void An_original_theme_chosen_later_stays()
    {
        var layout = new UiLayout { Version = 1, Theme = "Punish" };
        layout.Upgrade();
        layout.Theme = "Knight";
        layout.Upgrade();
        Assert.Equal("Knight", layout.Theme);
    }

    [Fact]
    public void A_layout_that_was_never_saved_stays_unsaved()
    {
        var layout = new UiLayout();
        layout.Upgrade();
        Assert.Equal((0, "Tireless"), (layout.Version, layout.Theme));
    }

    [Fact]
    public void Only_the_developer_pages_start_folded_and_every_section_can_be_switched()
    {
        var layout = new UiLayout();
        Assert.True(layout.IsOpen("Travel"));
        Assert.False(layout.IsOpen("Developer"));
        layout.Switch("Travel");
        layout.Switch("Developer");
        Assert.False(layout.IsOpen("Travel"));
        Assert.True(layout.IsOpen("Developer"));
        layout.Switch("Travel");
        Assert.True(layout.IsOpen("Travel"));
    }
}
