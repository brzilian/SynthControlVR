namespace SynthControl.Core
{
    /// <summary>Where a pointing ray meets the panel. The panel is the plane z = 0 of its own space, seen from -z.</summary>
    public static class PanelRay
    {
        public static bool Hit(System.Numerics.Vector3 from, System.Numerics.Vector3 direction, out float x, out float y)
        {
            x = y = 0;
            if (from.Z >= 0 || direction.Z <= 0.0001f) return false; // behind the panel, or pointing away from it
            float t = -from.Z / direction.Z;
            x = from.X + direction.X * t;
            y = from.Y + direction.Y * t;
            return true;
        }
    }
}
