using System;
using System.Numerics;

namespace SynthControl.Core
{
    /// <summary>
    /// Keeps the test panel where you can find it. It comes along with the head for a moment, then
    /// stays. If the head jumps (the headset has only now found its place), or the panel has been out
    /// of view or out of reach for a second, it comes back.
    /// </summary>
    public sealed class PanelKeeper
    {
        public const float Ahead = 0.45f, Below = 0.20f;          // m
        const float Jump = 0.3f, OutOfReach = 0.9f, OutOfView = 55f; // m, m, degrees
        const double Follow = 1.5, Patience = 1.0;                // s

        bool _started;
        double _followUntil, _awaySince = -1;
        Vector3 _lastHead;

        public Vector3 Position { get; private set; }
        /// <summary>Why it last came to you, for the log. Null when it didn't this frame.</summary>
        public string Reason { get; private set; }

        public void Restart() => _started = false;

        /// <returns>True when the panel has to be put at Position now.</returns>
        public bool Step(double now, Vector3 head, Vector3 gaze)
        {
            Reason = null;
            if (!Usable(head) || !Usable(gaze) || head == Vector3.Zero) return false; // not tracked yet

            if (!_started) Come(now, "start");
            else if (Vector3.Distance(head, _lastHead) > Jump) Come(now, "the head position jumped");
            else if (now >= _followUntil && Away(head, gaze))
            {
                if (_awaySince < 0) _awaySince = now;
                else if (now - _awaySince >= Patience) Come(now, "it was out of view or out of reach");
            }
            else _awaySince = -1;
            _lastHead = head;
            if (now >= _followUntil) return false;

            var flat = new Vector3(gaze.X, 0, gaze.Z);
            if (flat.LengthSquared() < 0.01f) flat = Position == Vector3.Zero ? Vector3.UnitZ : new Vector3(Position.X - head.X, 0, Position.Z - head.Z);
            if (flat.LengthSquared() < 0.0001f) flat = Vector3.UnitZ;
            Position = head + Vector3.Normalize(flat) * Ahead - Vector3.UnitY * Below;
            return true;
        }

        void Come(double now, string why)
        {
            _started = true;
            _followUntil = now + Follow;
            _awaySince = -1;
            Reason = why;
        }

        bool Away(Vector3 head, Vector3 gaze)
        {
            var to = Position - head;
            if (to.Length() > OutOfReach) return true;
            float cos = Vector3.Dot(Vector3.Normalize(to), Vector3.Normalize(gaze));
            return Math.Acos(Math.Clamp(cos, -1f, 1f)) * 180 / Math.PI > OutOfView;
        }

        static bool Usable(Vector3 v) => !float.IsNaN(v.X + v.Y + v.Z) && !float.IsInfinity(v.X + v.Y + v.Z);
    }
}
