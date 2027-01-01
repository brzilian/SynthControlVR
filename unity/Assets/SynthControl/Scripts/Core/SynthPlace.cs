using System;
using System.Collections.Generic;
using System.Numerics;

namespace SynthControl.Core
{
    /// <summary>A position and a turn. Combining two works as with Unity's transforms.</summary>
    public readonly struct RigidPose
    {
        public readonly Vector3 At;
        public readonly Quaternion Turn;
        public RigidPose(Vector3 at, Quaternion turn) { At = at; Turn = Quaternion.Normalize(turn); }

        public Vector3 Point(Vector3 local) => At + Vector3.Transform(local, Turn);
        public RigidPose Then(RigidPose local) => new RigidPose(Point(local.At), Turn * local.Turn);
        public RigidPose Inverse()
        {
            var back = Quaternion.Conjugate(Turn);
            return new RigidPose(-Vector3.Transform(At, back), back);
        }
        /// <summary>This pose as seen from another one.</summary>
        public RigidPose From(RigidPose other) => other.Inverse().Then(this);
        /// <summary>Degrees between two turns.</summary>
        public static float Angle(RigidPose a, RigidPose b) =>
            2f * (float)(Math.Acos(Math.Min(1f, Math.Abs(Quaternion.Dot(a.Turn, b.Turn)))) * 180 / Math.PI);
    }

    /// <summary>
    /// Where the synth is. Its own origin is the middle of the top front edge: X to the right, Y up, Z
    /// away from the player.
    /// </summary>
    public static class SynthPlace
    {
        // Yamaha: 911 x 325 x 90 mm.
        public const float Width = 0.911f, Depth = 0.325f, Height = 0.090f;
        public const float WidthTolerance = 0.04f;

        /// <summary>
        /// Moves the synth so that its marker is where it was just seen. The turn stays: the headset reads
        /// the marker's angle only to about a degree, which is 8 mm at the ends of the synth.
        /// </summary>
        public static RigidPose Corrected(RigidPose synth, RigidPose inMarker, RigidPose marker) =>
            new RigidPose(synth.At + marker.At - synth.Then(inMarker.Inverse()).At, synth.Turn);

        /// <summary>Could this be the marker on a synth that stands level? Says what is wrong, or null.</summary>
        public static string Doubt(RigidPose marker, float size, RigidPose? inMarker)
        {
            if (size > 0 && (size < 0.045f || size > 0.075f)) return "size " + (size * 100).ToString("0.0") + " cm";
            if (inMarker is RigidPose s)
            {
                float lean = (float)(Math.Acos(Math.Min(1f, Vector3.Transform(Vector3.UnitY, marker.Then(s).Turn).Y)) * 180 / Math.PI);
                if (lean > 8) return "leans " + lean.ToString("0") + " degrees";
            }
            return null;
        }

        /// <summary>From the two top front corners, as touched. The synth is taken to stand level from front to back.</summary>
        public static RigidPose FromCorners(Vector3 left, Vector3 right)
        {
            var x = Vector3.Normalize(right - left);
            var z = Vector3.Normalize(Vector3.Cross(x, Vector3.UnitY));
            var y = Vector3.Cross(z, x);
            var axes = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
            return new RigidPose((left + right) / 2, Quaternion.CreateFromRotationMatrix(axes));
        }
    }

    /// <summary>
    /// Collects sightings of the marker until enough of them agree, and gives the average of those. The
    /// Quest often takes the marker to be 10 cm wide at first, and so puts it too far away. So when the
    /// marker's place is known, sightings there win, and another place has to be seen for long and alone.
    /// </summary>
    public sealed class MarkerSightings
    {
        public const float Near = 0.010f, Home = 0.030f;
        const int Enough = 5, EnoughElsewhere = 20;
        const double Patience = 3, PatienceElsewhere = 5; // s, for a headset that reports a still marker only once

        readonly List<RigidPose> _seen = new List<RigidPose>();
        List<RigidPose> _chosen = new List<RigidPose>();
        double _lastChange;

        /// <summary>How many count.</summary>
        public int Count => _chosen.Count;
        public int Ignored => _seen.Count - Count;
        /// <summary>The farthest of those that count from their average, in meters.</summary>
        public float Spread { get; private set; }
        public IReadOnlyList<RigidPose> All => _seen;

        /// <param name="expected">Where it should be right now: after a headset break, that moves for a moment.</param>
        /// <returns>True once there are enough.</returns>
        public bool Add(double now, RigidPose pose, RigidPose? expected = null)
        {
            if (_seen.Count == 0 || _seen[_seen.Count - 1].At != pose.At || _seen[_seen.Count - 1].Turn != pose.Turn)
            {
                _seen.Add(pose);
                _lastChange = now;
            }
            double still = now - _lastChange;
            if (expected is RigidPose e)
            {
                var home = _seen.FindAll(p => Vector3.Distance(p.At, e.At) <= Home);
                if (home.Count > 0)
                {
                    _chosen = Around(home[home.Count - 1], home);
                    return _chosen.Count >= Enough || still >= Patience;
                }
                _chosen = Around(pose, _seen);
                return _chosen.Count >= EnoughElsewhere || still >= PatienceElsewhere;
            }
            _chosen = Around(pose, _seen);
            return _chosen.Count >= Enough || still >= Patience;
        }

        static List<RigidPose> Around(RigidPose middle, List<RigidPose> all) => all.FindAll(p => Vector3.Distance(p.At, middle.At) <= Near);

        public RigidPose Average()
        {
            var at = Vector3.Zero;
            var turn = new Quaternion(0, 0, 0, 0);
            foreach (var p in _chosen)
            {
                at += p.At;
                turn += Quaternion.Dot(p.Turn, _chosen[0].Turn) < 0 ? -p.Turn : p.Turn; // both signs mean the same turn
            }
            at /= _chosen.Count;
            Spread = 0;
            foreach (var p in _chosen) Spread = Math.Max(Spread, Vector3.Distance(p.At, at));
            return new RigidPose(at, turn);
        }
    }

    /// <summary>The gate of milestone 2: the marker stays within 1 cm of where the anchor says it is.</summary>
    public sealed class DriftLog
    {
        public const float Limit = 0.010f;
        public const int Needed = 10;

        public int Checks { get; private set; }
        public float Worst { get; private set; }
        float _sum;

        public void Add(float distance)
        {
            Checks++;
            _sum += distance;
            Worst = Math.Max(Worst, distance);
        }

        public string Summary => (Checks >= Needed && Worst <= Limit ? "PASS" : "NOT YET") + ": " + Checks + " checks, worst " + Mm(Worst)
            + ", average " + Mm(Checks == 0 ? 0 : _sum / Checks) + (Checks < Needed ? ". It needs at least " + Needed + " checks" : "");

        public static string Mm(float meters) => (meters * 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " mm";
    }
}
