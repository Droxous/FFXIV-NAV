using System.Numerics;

// The little that the flight search uses of the game's libraries and of the settings, since the tests run without them.
#pragma warning disable IDE0130
namespace FFXIVClientStructs.FFXIV.Common.Component.BGCollision.Math
{
    public struct AABB
    {
        public Vector3 Min;
        public Vector3 Max;
    }

    public struct Matrix4x3
    {
        public Vector3 Row0, Row1, Row2, Row3;
        public readonly Vector3 TransformCoordinate(Vector3 p) => p.X * Row0 + p.Y * Row1 + p.Z * Row2 + Row3;
    }
}

namespace MappingTheRealm.Navigation
{
    internal sealed class NavigationPreferences
    {
        internal static NavigationPreferences Current { get; } = new();
        internal (float CornerRadius, int Style) Movement { get; } = (0, 0);
        internal (float Randomness, int Unused) Flight { get; } = (0, 0);
    }
}
