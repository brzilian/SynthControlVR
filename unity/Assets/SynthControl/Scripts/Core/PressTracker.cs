namespace SynthControl.Core
{
    /// <summary>
    /// One finger over one button. The finger has to be seen in front of the button first, then go
    /// 6 mm in, as in LiveVR. Coming from the side or from behind does nothing.
    /// </summary>
    public sealed class PressTracker
    {
        public const float ArmAt = 0.005f, PressAt = -0.006f, TooDeep = -0.08f;
        bool _armed;

        public bool Down { get; private set; }

        /// <param name="height">Fingertip in front of the surface, meters. Negative is behind it.</param>
        /// <returns>True on the frame in which it is pressed.</returns>
        public bool Step(float height, bool inside)
        {
            if (!inside) { _armed = Down = false; return false; }
            if (height >= ArmAt) { _armed = true; Down = false; return false; }
            if (!_armed || Down || height > PressAt || height < TooDeep) return false;
            _armed = false;
            Down = true;
            return true;
        }
    }
}
