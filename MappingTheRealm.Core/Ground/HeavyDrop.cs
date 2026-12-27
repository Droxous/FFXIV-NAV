namespace MappingTheRealm.Ground;

/// <summary>What a drop costs beside its length: from 10 yalms on the character is hurt and stays down for a moment.</summary>
public static class HeavyDrop
{
    public const float Height = 10;

    /// <summary>Deeper drops, which take a third of the health and more, are only for places without another way.</summary>
    public const float LastResort = 20;

    // About two seconds until it can walk again.
    private const float LandingWait = 12;
    private const float FullHealth = 40;

    /// <returns>The estimated part of the health that is lost, from 0 to 1.</returns>
    public static double Loss(float yalms)
    {
        if (!float.IsFinite(yalms) || yalms < Height) return 0;
        var excess = Math.Min(1, (yalms - Height) / 20d);
        return 0.10 + 0.90 * excess * excess;
    }

    /// <returns>The yalms of walking that are worth avoiding the drop.</returns>
    public static float Cost(float yalms) => yalms < Height ? 0 : LandingWait + FullHealth * (float)Loss(yalms);
}
