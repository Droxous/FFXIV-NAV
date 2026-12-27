using MappingTheRealm.Runtime;
using MappingTheRealm.WorldTravel;

namespace MappingTheRealm.Navigation;

// Learns how long travelling takes, loading screens included.
internal sealed partial class NavigationSession
{
    internal TravelTimes Times { get; }

    private void UseTravelTimes()
    {
        var usual = MappingNavigator.TravelCostModel.LearnedTimes.Usual;
        MappingNavigator.TravelCostModel.Learned = new(
            Times.Seconds(TravelLeg.Teleport, usual.Teleport), Times.Seconds(TravelLeg.Aethernet, usual.Aethernet),
            Times.Seconds(TravelLeg.ZoneExit, usual.ZoneExit), Times.Seconds(TravelLeg.Warp, usual.Warp),
            Times.Seconds(TravelLeg.LocalWarp, usual.LocalWarp), Times.Seconds(TravelLeg.Mount, usual.Mount));
    }

    private void NoteTravelTime(TravelLeg leg, float seconds)
    {
        if (!Times.Observe(leg, seconds)) return;
        Svc.Log.Debug("{Leg} took {Seconds:F1} s", leg, seconds);
        UseTravelTimes();
    }
}
