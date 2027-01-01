using System;
using System.Collections.Generic;
using System.Globalization;
using Meta.XR.MRUtilityKit;
using SynthControl.Core;
using SynthControl.Test;
using UnityEngine;
using UnityEngine.Android;

namespace SynthControl.Place
{
    /// <summary>
    /// Milestone 2. Finds the QR marker on the synth, puts an outline over the real one, holds it there
    /// with a spatial anchor, and measures how far the two drift apart.
    /// </summary>
    public class SynthAnchor : MonoBehaviour
    {
        public const string Payload = "SCVR:SY55";
        const string OffsetKey = "SynthControl.SY55.InMarker", AnchorKey = "SynthControl.SY55.Anchor", FixKey = "SynthControl.SY55.Correction";
        const float WorthFixing = 0.003f, Moved = 0.05f, FixTime = 0.5f; // m, m, s
        const double SeekTimeout = 30, AutoEvery = 60, AutoFor = 30 * 60;

        enum Step { Idle, Permission, Seek, TouchLeft, TouchRight, Loading }

        public Pointers pointers;
        public Material material;

        public event Action<string> Log;
        /// <summary>Details for the file only.</summary>
        public event Action<string> Note;
        /// <summary>What to do now, to show in front of the eyes. Null when there is nothing to do.</summary>
        public string Prompt { get; private set; }

        /// <summary>The synth, once it is placed. Its origin is the middle of the top front edge.</summary>
        public Transform Synth { get; private set; }
        /// <summary>True while a pinch means "the finger is on the corner".</summary>
        public bool Touching => _step == Step.TouchLeft || _step == Step.TouchRight;

        GameObject _held;     // what the Quest's anchor moves. The synth is inside it, so that it can be corrected
        Vector3 _fixFrom, _fixTo;
        double _fixStart = -1;

        readonly List<MRUKTrackable> _codes = new List<MRUKTrackable>();
        readonly HashSet<string> _others = new HashSet<string>();
        readonly Queue<(double At, Vector3 Tip)>[] _tips = { new Queue<(double, Vector3)>(), new Queue<(double, Vector3)>() };
        readonly bool[] _wasHeld = new bool[2];
        readonly List<string> _notes = new List<string>();
        System.Numerics.Vector3 _lastSeen;
        int _doubted;
        MarkerSightings _sightings;
        MaterialPropertyBlock _props;
        DriftLog _drift = new DriftLog();
        Step _step;
        bool _checking, _auto, _checkOnReturn;
        double _since, _nextAuto, _autoUntil, _placedAt = -1;
        RigidPose _marker;    // in the world, as last seen
        RigidPose? _inMarker; // the synth, from the marker
        System.Numerics.Vector3 _left;
        GameObject _leftDot;
        const float SameCorner = 0.3f;
        Vector2 _markerSize = new Vector2(0.06f, 0.06f);

        static double Now => Time.realtimeSinceStartupAsDouble;
        static bool OnHeadset => Application.platform == RuntimePlatform.Android;

        void Start()
        {
            _props = new MaterialPropertyBlock();
            _inMarker = ReadPose(PlayerPrefs.GetString(OffsetKey, ""));
            if (OnHeadset && _inMarker.HasValue && Guid.TryParse(PlayerPrefs.GetString(AnchorKey, ""), out var id)) Load(id);
        }

        // ---- the buttons

        public void FindMarker()
        {
            if (_auto) EndAuto();
            Seek(false);
        }

        public void TouchCorners()
        {
            if (!OnHeadset) { Say("The marker test runs on the headset only."); return; }
            if (_auto) EndAuto();
            if (_step == Step.Loading) { Say("Still looking for the place from last time."); return; }
            _inMarker = null;
            PlayerPrefs.DeleteKey(OffsetKey);
            Seek(false);
        }

        public void Check()
        {
            if (Synth == null) { Say("Place the SY55 first: press Find marker."); return; }
            if (_step == Step.Idle) Seek(true);
        }

        public void ToggleAuto()
        {
            if (_auto) { EndAuto(); return; }
            if (Synth == null) { Say("Place the SY55 first: press Find marker."); return; }
            _auto = true;
            _drift = new DriftLog();
            _nextAuto = Now;
            _autoUntil = Now + AutoFor;
            Say("Checking every minute for 30 minutes. Play as usual, and look at the marker now and then.");
        }

        public void Forget()
        {
            Cancel();
            Remove();
            _inMarker = null;
            PlayerPrefs.DeleteKey(OffsetKey);
            PlayerPrefs.DeleteKey(AnchorKey);
            PlayerPrefs.DeleteKey(FixKey);
            PlayerPrefs.Save();
            Say("Forgot where the SY55 is.");
        }

        public void Cancel()
        {
            if (_auto) EndAuto();
            if (_step == Step.Loading) return;
            _step = Step.Idle;
            Scan(false);
        }

        // ----

        void Say(string line) => Log?.Invoke(line);

        void EndAuto()
        {
            _auto = false;
            Say("Drift: " + _drift.Summary + ".");
        }

        void Seek(bool checking)
        {
            if (!OnHeadset) { Say("The marker test runs on the headset only."); return; }
            if (_step == Step.Loading) { Say("Still looking for the place from last time."); return; }
            _checking = checking;
            _sightings = new MarkerSightings();
            _notes.Clear();
            _doubted = 0;
            _since = Now;
            if (!Permission.HasUserAuthorizedPermission(OVRPermissionsRequester.ScenePermission))
            {
                _step = Step.Permission;
                Say("Allow the app to use spatial data. The Quest needs that to see the marker.");
                Permission.RequestUserPermission(OVRPermissionsRequester.ScenePermission);
                return;
            }
            _step = Step.Seek;
            Scan(true);
            if (!checking) Say("Look at the marker on the SY55.");
        }

        void Scan(bool on)
        {
            if (MRUK.Instance == null)
            {
                if (!on) return;
                var go = new GameObject("MRUK");
                go.SetActive(false); // its settings have to be there before it wakes
                var kit = go.AddComponent<MRUK>();
                kit.EnableWorldLock = false; // our own anchor does this, and only one thing should move the world
                kit.SceneSettings = new MRUK.MRUKSettings { LoadSceneOnStartup = false };
                kit.SceneSettings.TrackableAdded.AddListener(Found);
                kit.SceneSettings.TrackableRemoved.AddListener(Lost);
                go.SetActive(true);
            }
            var tracker = MRUK.Instance.SceneSettings.TrackerConfiguration;
            tracker.QRCodeTrackingEnabled = on;
            MRUK.Instance.SceneSettings.TrackerConfiguration = tracker;
        }

        void Found(MRUKTrackable code)
        {
            if (code.TrackableType != OVRAnchor.TrackableType.QRCode) return;
            _codes.Add(code);
            string says = code.MarkerPayloadString ?? "no text";
            if (says != Payload && _others.Add(says)) Say("That is another QR code. This one says: " + (says.Length > 40 ? says.Substring(0, 40) : says));
        }

        void Lost(MRUKTrackable code)
        {
            _codes.Remove(code);
            if (code != null) Destroy(code.gameObject);
        }

        void Update()
        {
            RememberTips();
            Glide();
            Prompt = _step == Step.TouchLeft ? "Touch the front LEFT corner.\nPinch with your other hand."
                : _step == Step.TouchRight ? "Now the front RIGHT corner.\nPinch with your other hand."
                : _step == Step.Seek ? "Look at the marker" : null;
            if (_leftDot != null && _step != Step.TouchRight) Destroy(_leftDot);
            switch (_step)
            {
                case Step.Permission:
                    if (Permission.HasUserAuthorizedPermission(OVRPermissionsRequester.ScenePermission)) Seek(_checking);
                    else if (Now - _since > 60) { _step = Step.Idle; Say("No permission for spatial data. Allow it in the headset's settings, under this app."); }
                    break;
                case Step.Seek: Look(); break;
                case Step.TouchLeft:
                case Step.TouchRight: Touch(); break;
            }
            for (int i = 0; i < 2; i++) _wasHeld[i] = pointers.Sides[i].Held;

            if (_step != Step.Idle || Synth == null) return;
            if (_auto && Now >= _autoUntil) EndAuto();
            else if (_auto && Now >= _nextAuto) { _nextAuto = Now + AutoEvery; Seek(true); }
            else if (_checkOnReturn) { _checkOnReturn = false; Seek(true); }
        }

        void Look()
        {
            foreach (var code in _codes)
            {
                if (code == null || !code.IsTracked || code.MarkerPayloadString != Payload || !MRUK.Instance.TrackerConfiguration.QRCodeTrackingEnabled) continue;
                var t = code.transform;
                var middle = Vector3.zero;
                var size = Vector2.zero;
                if (code.PlaneRect is Rect r)
                {
                    middle = new Vector3(r.center.x, r.center.y, 0);
                    size = r.size;
                }
                var pose = new RigidPose(N(t.TransformPoint(middle)), N(t.rotation));
                string doubt = SynthPlace.Doubt(pose, size.x, _inMarker);
                if (pose.At != _lastSeen)
                {
                    _lastSeen = pose.At;
                    var head = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
                    _notes.Add("  marker seen at " + Place(pose.At) + ", size " + (size.x * 100).ToString("0.0") + " cm, from " + Place(N(head))
                        + (doubt == null ? "" : ", not counted: " + doubt));
                    if (doubt != null) _doubted++;
                }
                if (doubt != null || !_sightings.Add(Now, pose, Expected())) continue;
                if (size.x > 0) _markerSize = size;
                Scan(false);
                _marker = _sightings.Average();
                WriteNotes();
                Seen();
                return;
            }
            if (Now - _since < SeekTimeout) return;
            _step = Step.Idle;
            Scan(false);
            WriteNotes();
            Say(_auto ? "Check skipped: the marker wasn't in view." : "Can't see the marker. Move closer, add light, and keep all of it in view, with its white border.");
        }

        void Seen()
        {
            string how = _sightings.Count + (_sightings.Count == 1 ? " sighting" : " sightings within " + DriftLog.Mm(_sightings.Spread))
                + (_sightings.Ignored + _doubted == 0 ? "" : ", " + (_sightings.Ignored + _doubted) + " wrong ones ignored");
            if (_checking) { _step = Step.Idle; Compare(how); return; }
            Say("Marker found: " + (_markerSize.x * 100).ToString("0.0") + " x " + (_markerSize.y * 100).ToString("0.0") + " cm, " + how + ".");
            if (_inMarker.HasValue) { Put(_marker.Then(_inMarker.Value)); return; }
            Remove();
            _step = Step.TouchLeft;
            Say("Touch the SY55's top front LEFT corner with one index finger, and pinch with the other hand.");
        }

        void Compare(string how)
        {
            if (Synth == null || !_inMarker.HasValue) return;
            var synth = Here(Synth);
            var expected = synth.Then(_inMarker.Value.Inverse());
            var off = System.Numerics.Vector3.Transform(_marker.At - expected.At, System.Numerics.Quaternion.Conjugate(synth.Turn));
            float distance = off.Length();
            if (_auto) _drift.Add(distance);
            var bare = Here(_held.transform).Then(_inMarker.Value.Inverse()); // had nothing been corrected
            Say("Drift " + DriftLog.Mm(distance) + " (right " + Mm(off.X) + ", up " + Mm(off.Y) + ", back " + Mm(off.Z) + "), turned "
                + RigidPose.Angle(_marker, expected).ToString("0.0") + " degrees" + (_placedAt < 0 ? "" : ", after " + ((Now - _placedAt) / 60).ToString("0") + " min") + ". Anchor alone: " + DriftLog.Mm(System.Numerics.Vector3.Distance(_marker.At, bare.At)) + ". " + how + ".");
            if (distance < WorthFixing) return;
            if (distance > Moved) Say("The SY55 has moved. Following it.");
            _fixFrom = Synth.localPosition;
            _fixTo = _held.transform.InverseTransformPoint(U(SynthPlace.Corrected(synth, _inMarker.Value, _marker).At));
            _fixStart = Now;
            PlayerPrefs.SetString(FixKey, WritePose(new RigidPose(N(_fixTo), System.Numerics.Quaternion.Identity)));
            PlayerPrefs.Save();
        }

        // Slowly enough not to startle a hand on the panel.
        void Glide()
        {
            if (_fixStart < 0 || Synth == null) return;
            float t = Mathf.Clamp01((float)(Now - _fixStart) / FixTime);
            Synth.localPosition = Vector3.Lerp(_fixFrom, _fixTo, t * t * (3 - 2 * t));
            if (t >= 1) _fixStart = -1;
        }

        Transform Body(GameObject held, Vector3 correction)
        {
            var body = new GameObject("Body").transform;
            body.SetParent(held.transform, false);
            body.localPosition = correction;
            Draw(body);
            _held = held;
            return body;
        }

        RigidPose? Expected() => Synth != null && _inMarker.HasValue ? Here(Synth).Then(_inMarker.Value.Inverse()) : (RigidPose?)null;

        static string Place(System.Numerics.Vector3 v) => Mm(v.X) + ", " + Mm(v.Y) + ", " + Mm(v.Z);

        void WriteNotes()
        {
            foreach (var line in _notes) Note?.Invoke(line);
            _notes.Clear();
        }

        static string Mm(float meters) => (meters * 1000).ToString("0.0");

        // ---- the corners

        // The finger moves a little when the other hand pinches, so its place just before that counts.
        void RememberTips()
        {
            for (int i = 0; i < 2; i++)
            {
                var q = _tips[i];
                if (pointers.Sides[i].Tip is Vector3 tip) q.Enqueue((Now, tip));
                while (q.Count > 0 && Now - q.Peek().At > 0.4) q.Dequeue();
            }
        }

        void Touch()
        {
            for (int i = 0; i < 2; i++)
            {
                if (!pointers.Sides[i].Held || _wasHeld[i]) continue;
                var sum = Vector3.zero;
                int n = 0;
                foreach (var (at, tip) in _tips[1 - i])
                {
                    if (Now - at < 0.1) continue;
                    sum += tip;
                    n++;
                }
                if (n < 5) { Say("Keep the touching hand in view, then pinch with the other one."); continue; }
                var corner = N(sum * (1f / n) - Vector3.up * 0.007f); // the tracked point is inside the fingertip
                if (_step == Step.TouchLeft)
                {
                    _left = corner;
                    _step = Step.TouchRight;
                    _leftDot = Dot(corner);
                    Say("Now the top front RIGHT corner, the same way.");
                    return;
                }
                float width = System.Numerics.Vector3.Distance(_left, corner);
                if (width < SameCorner) { Say("That is still the left corner. Move to the RIGHT one, then pinch."); continue; }
                if (Math.Abs(width - SynthPlace.Width) > SynthPlace.WidthTolerance)
                {
                    _step = Step.TouchLeft;
                    Say("Those are " + (width * 100).ToString("0.0") + " cm apart, but an SY55 is 91.1 cm wide. Start again with the LEFT corner.");
                    return;
                }
                Say("Corners are " + (width * 100).ToString("0.0") + " cm apart. An SY55 is 91.1 cm.");
                var synth = SynthPlace.FromCorners(_left, corner);
                _inMarker = synth.From(_marker);
                PlayerPrefs.SetString(OffsetKey, WritePose(_inMarker.Value));
                PlayerPrefs.Save();
                Put(synth);
                return;
            }
        }

        // ---- the anchor

        async void Put(RigidPose synth)
        {
            _step = Step.Idle;
            Remove();
            var go = new GameObject("SY55");
            go.transform.SetPositionAndRotation(U(synth.At), U(synth.Turn));
            Synth = Body(go, Vector3.zero);
            PlayerPrefs.DeleteKey(FixKey);
            _placedAt = Now;
            Say("SY55 placed. Does the outline sit on it, and the square on the marker?");
            try
            {
                var anchor = go.AddComponent<OVRSpatialAnchor>();
                bool there = await anchor.WhenLocalizedAsync();
                if (this == null || anchor == null || _held != go) return; // placed again since
                if (!there) { Say("The Quest couldn't anchor it, so it may drift. Look around the room, then press Find marker again."); return; }
                var saved = await anchor.SaveAnchorAsync();
                if (this == null || anchor == null || _held != go) return;
                if (saved.Success)
                {
                    PlayerPrefs.SetString(AnchorKey, anchor.Uuid.ToString());
                    PlayerPrefs.Save();
                    Say("Anchored, and saved for next time.");
                }
                else Say("Anchored, but not saved for next time: " + saved.Status + ".");
            }
            catch (Exception e) { Say("Anchor failed: " + e.Message); }
        }

        async void Load(Guid id)
        {
            _step = Step.Loading;
            string problem = "it isn't saved any more";
            try
            {
                var found = new List<OVRSpatialAnchor.UnboundAnchor>();
                var result = await OVRSpatialAnchor.LoadUnboundAnchorsAsync(new[] { id }, found);
                if (this == null) return;
                if (!result.Success) problem = result.Status.ToString();
                else if (found.Count > 0)
                {
                    var unbound = found[0];
                    if (await unbound.LocalizeAsync(20))
                    {
                        if (this == null) return;
                        var go = new GameObject("SY55");
                        if (unbound.TryGetPose(out var pose)) go.transform.SetPositionAndRotation(pose.position, pose.rotation);
                        unbound.BindTo(go.AddComponent<OVRSpatialAnchor>());
                        Synth = Body(go, U(ReadPose(PlayerPrefs.GetString(FixKey, ""))?.At ?? default));
                        problem = null;
                    }
                    else problem = "the Quest doesn't recognize the room yet";
                }
            }
            catch (Exception e) { problem = e.Message; }
            if (this == null) return;
            _step = Step.Idle;
            if (problem == null) { Say("SY55 found again where it was last time."); _checkOnReturn = true; }
            else Say("Couldn't find the SY55's place from last time: " + problem + ". Press Find marker.");
        }

        void Remove()
        {
            if (_held != null) Destroy(_held);
            _held = null;
            Synth = null;
            _fixStart = -1;
            _placedAt = -1;
        }

        void OnApplicationPause(bool paused)
        {
            if (!paused && Synth != null) _checkOnReturn = true; // headset back on: is it still in place?
        }

        // ---- the outline

        void Draw(Transform synth)
        {
            float w = SynthPlace.Width / 2, d = SynthPlace.Depth, h = SynthPlace.Height;
            var blue = new Color(0.56f, 0.89f, 0.91f);
            Bar(synth, new Vector3(-w, 0, 0), new Vector3(w, 0, 0), blue);
            Bar(synth, new Vector3(-w, 0, d), new Vector3(w, 0, d), blue);
            foreach (float x in new[] { -w, w })
            {
                Bar(synth, new Vector3(x, 0, 0), new Vector3(x, 0, d), blue);
                Bar(synth, new Vector3(x, 0, 0), new Vector3(x, -h, 0), blue);
                Bar(synth, new Vector3(x, 0, d), new Vector3(x, -h, d), blue);
            }
            if (!_inMarker.HasValue) return;
            // A square on the marker's edge: the easiest place to see a millimeter.
            var marker = new GameObject("Marker").transform;
            marker.SetParent(synth, false);
            var m = _inMarker.Value.Inverse();
            marker.localPosition = U(m.At);
            marker.localRotation = U(m.Turn);
            float mx = _markerSize.x / 2, my = _markerSize.y / 2;
            var amber = new Color(1f, 0.7f, 0.2f);
            foreach (float s in new[] { -1f, 1f })
            {
                Bar(marker, new Vector3(-mx, s * my, 0), new Vector3(mx, s * my, 0), amber);
                Bar(marker, new Vector3(s * mx, -my, 0), new Vector3(s * mx, my, 0), amber);
            }
        }

        GameObject Dot(System.Numerics.Vector3 at)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(go.GetComponent<Collider>());
            go.transform.position = U(at);
            go.transform.localScale = new Vector3(0.012f, 0.012f, 0.012f);
            Paint(go.GetComponent<Renderer>(), new Color(1f, 0.7f, 0.2f));
            return go;
        }

        void Bar(Transform parent, Vector3 a, Vector3 b, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = (a + b) * 0.5f;
            const float thin = 0.0015f;
            var along = b - a;
            go.transform.localScale = new Vector3(Mathf.Abs(along.x) + thin, Mathf.Abs(along.y) + thin, Mathf.Abs(along.z) + thin);
            Paint(go.GetComponent<Renderer>(), color);
        }

        void Paint(Renderer r, Color color)
        {
            if (material != null) r.sharedMaterial = material;
            r.GetPropertyBlock(_props);
            _props.SetColor("_BaseColor", color);
            r.SetPropertyBlock(_props);
        }

        // ---- between Unity and Core

        static System.Numerics.Vector3 N(Vector3 v) => new System.Numerics.Vector3(v.x, v.y, v.z);
        static System.Numerics.Quaternion N(Quaternion q) => new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
        static Vector3 U(System.Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);
        static Quaternion U(System.Numerics.Quaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W);
        static RigidPose Here(Transform t) => new RigidPose(N(t.position), N(t.rotation));

        static string WritePose(RigidPose p) => string.Format(CultureInfo.InvariantCulture, "{0:R} {1:R} {2:R} {3:R} {4:R} {5:R} {6:R}",
            p.At.X, p.At.Y, p.At.Z, p.Turn.X, p.Turn.Y, p.Turn.Z, p.Turn.W);

        static RigidPose? ReadPose(string text)
        {
            var parts = text.Split(' ');
            var v = new float[7];
            if (parts.Length != 7) return null;
            for (int i = 0; i < 7; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
            return new RigidPose(new System.Numerics.Vector3(v[0], v[1], v[2]), new System.Numerics.Quaternion(v[3], v[4], v[5], v[6]));
        }
    }
}
