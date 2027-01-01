using System;
using System.Collections.Generic;
using System.IO;
using SynthControl.Core;
using SynthControl.Midi;
using SynthControl.Place;
using TMPro;
using UnityEngine;

namespace SynthControl.Test
{
    /// <summary>
    /// Milestones 1 and 2. Put this on an empty object: it makes the rest. One plain panel with buttons
    /// and a log. In the Editor the same buttons are drawn in the Game view for the mouse.
    /// </summary>
    public class ConnectionTest : MonoBehaviour
    {
        [Tooltip("A URP Lit material. Fills in by itself.")]
        public Material material;

        const float ButtonW = 0.078f, ButtonH = 0.042f, Gap = 0.012f, TipRadius = 0.007f, Top = 0.17f, Bottom = -0.215f;
        const int Columns = 6, LogLines = 11;

        sealed class Button
        {
            public string Label;
            public Action Do;
            public Vector2 At;
            public Renderer Body;
            public readonly PressTracker[] Fingers = { new PressTracker(), new PressTracker() };
            public float LitUntil;
        }

        readonly List<Button> _buttons = new List<Button>();
        readonly List<string> _lines = new List<string>();
        MidiPluginLink _link;
        Sy55Session _session;
        Pointers _pointers;
        SynthAnchor _anchor;
        Transform _ridesOn; // the synth that the panel keeps its place on
        Vector3 _onSynth;
        float _height; // of the panel's middle above the synth's top, in meters
        const string HeightKey = "SynthControl.PanelHeight";
        Quaternion _faceOnSynth;
        Transform _panel;
        readonly Transform[] _tipDots = new Transform[2], _rayDots = new Transform[2];
        readonly bool[] _wasHeld = new bool[2];
        TextMeshPro _status, _tracking, _log, _prompt;
        string _lastTracking = "";
        MaterialPropertyBlock _props;
        string _file;
        readonly PanelKeeper _keeper = new PanelKeeper();
        bool _cameraMissing;

#if UNITY_EDITOR
        void OnValidate()
        {
            if (material != null) return;
            material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat");
            if (material != null) UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        void Awake() => _pointers = gameObject.AddComponent<Pointers>();

        void Start()
        {
            _file = Path.Combine(Application.persistentDataPath, "connection-test.txt");
            _props = new MaterialPropertyBlock();
            // Made switched off, so that its log is connected before it starts.
            var midi = new GameObject("MIDI");
            midi.SetActive(false);
            _link = midi.AddComponent<MidiPluginLink>();
            _session = new Sy55Session(_link.Send);
            _session.Log += Write;
            _session.NotFound += () =>
            {
                if (_link.Pair()) Write("Pairing, in case the Bluetooth device ignores strangers. Accept if the Quest asks, then press Find SY55 again.");
            };
            _link.Log += Write;
            _link.Received += _session.Receive;
            _link.OutputChanged += _session.Forget;

            Add("Find\nBluetooth", _link.FindBluetooth);
            Add("Next port", _link.NextOutput);
            Add("Play note", _link.PlayNote);
            Add("Find SY55", _session.FindSynth);
            Add("Read voice", _session.Read);
            Add("Stop", () => { _session.Stop(); _anchor.Cancel(); });
            Add("Cutoff -", () => _session.Nudge(-8));
            Add("Cutoff +", () => _session.Nudge(8));
            Add("Sweep", _session.Sweep);
            Add("Restore", _session.Restore);
            Add("Read x100", _session.Soak);
            var place = new GameObject("Synth place");
            place.SetActive(false);
            _anchor = place.AddComponent<SynthAnchor>();
            _anchor.pointers = _pointers;
            _anchor.material = material;
            _anchor.Log += Write;
            _anchor.Note += Note;
            Add("Find\nmarker", _anchor.FindMarker);
            Add("Touch\ncorners", _anchor.TouchCorners);
            Add("Check\ndrift", _anchor.Check);
            Add("Check for\n30 min", _anchor.ToggleAuto);
            Add("Forget\nplace", _anchor.Forget);
            Add("Panel\nup", () => Raise(0.03f));
            Add("Panel\ndown", () => Raise(-0.03f));
            _height = PlayerPrefs.GetFloat(HeightKey, 0.36f);
            BuildPanel();
            Write("Connection test started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ".");
            midi.SetActive(true);
            place.SetActive(true);
        }

        void Add(string label, Action act)
        {
            int i = _buttons.Count;
            float step = ButtonW + Gap;
            _buttons.Add(new Button
            {
                Label = label, Do = act,
                At = new Vector2((i % Columns - (Columns - 1) / 2f) * step, -0.075f - i / Columns * (ButtonH + Gap))
            });
        }

        // The panel's front faces its own -Z, toward you, which is also how TextMeshPro reads.
        void Raise(float by)
        {
            if (_anchor.Synth == null) { Write("Place the SY55 first. The panel's height is measured from it."); return; }
            _height = Mathf.Clamp(_height + by, 0.24f, 0.75f);
            PlayerPrefs.SetFloat(HeightKey, _height);
            PlayerPrefs.Save();
            _ridesOn = null; // placed again, facing you
            Write("Panel height: " + (_height * 100).ToString("0") + " cm above the SY55.");
        }

        void BuildPanel()
        {
            _panel = new GameObject("Panel").transform;
            Block("Back", new Vector3(0, (Top + Bottom) / 2f, 0.012f), new Vector3(0.56f, Top - Bottom, 0.008f), new Color(0.07f, 0.07f, 0.09f));
            _status = Label("Status", new Vector3(0, 0.152f, 0), new Vector2(0.52f, 0.02f), 0.006f, TextAlignmentOptions.Left);
            _tracking = Label("Tracking", new Vector3(0, 0.136f, 0), new Vector2(0.52f, 0.016f), 0.005f, TextAlignmentOptions.Left);
            _tracking.color = new Color(0.56f, 0.89f, 0.91f);
            _log = Label("Log", new Vector3(0, 0.04f, 0), new Vector2(0.52f, 0.165f), 0.005f, TextAlignmentOptions.BottomLeft);
            _prompt = Label("Prompt", new Vector3(0, 0, 0), new Vector2(0.4f, 0.06f), 0.010f, TextAlignmentOptions.Center);
            _prompt.transform.SetParent(null, false);
            foreach (var b in _buttons)
            {
                b.Body = Block(b.Label, new Vector3(b.At.x, b.At.y, 0.004f), new Vector3(ButtonW, ButtonH, 0.008f), Color.gray);
                Label(b.Label, new Vector3(b.At.x, b.At.y, -0.001f), new Vector2(ButtonW, ButtonH), 0.005f, TextAlignmentOptions.Center).text = b.Label;
            }
            for (int i = 0; i < 2; i++)
            {
                _tipDots[i] = Dot("Fingertip", 0.012f, new Color(0.56f, 0.89f, 0.91f));
                _rayDots[i] = Dot("Pointer", 0.008f, Color.white);
            }
        }

        Transform Dot(string label, float size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = label;
            go.transform.localScale = new Vector3(size, size, size);
            Destroy(go.GetComponent<Collider>()); // nothing should stand on it or bump into it
            var r = go.GetComponent<Renderer>();
            if (material != null) r.sharedMaterial = material;
            Paint(r, color);
            go.SetActive(false);
            return go.transform;
        }

        Renderer Block(string label, Vector3 at, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = label;
            go.transform.SetParent(_panel, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            Destroy(go.GetComponent<Collider>()); // nothing should stand on it or bump into it
            var r = go.GetComponent<Renderer>();
            if (material != null) r.sharedMaterial = material;
            Paint(r, color);
            return r;
        }

        void Paint(Renderer r, Color c)
        {
            r.GetPropertyBlock(_props);
            _props.SetColor("_BaseColor", c);
            r.SetPropertyBlock(_props);
        }

        TextMeshPro Label(string label, Vector3 at, Vector2 box, float capHeight, TextAlignmentOptions align)
        {
            var go = new GameObject(label + " text");
            go.transform.SetParent(_panel, false);
            go.transform.localPosition = at;
            var t = go.AddComponent<TextMeshPro>();
            t.fontSize = capHeight / 0.07f; // in meters, a capital is about 0.07 x the font size
            t.alignment = align;
            t.color = new Color(0.92f, 0.94f, 0.95f);
            t.rectTransform.sizeDelta = box;
            return t;
        }

        void Update()
        {
            _session.Tick(Time.realtimeSinceStartupAsDouble);
            Place();
            var over = new Button[2]; // what each ray points at
            for (int i = 0; i < 2; i++) over[i] = Point(i);
            foreach (var b in _buttons)
            {
                bool hover = b == over[0] || b == over[1];
                for (int i = 0; i < 2; i++)
                {
                    if (_pointers.Sides[i].Tip is Vector3 tip)
                    {
                        var p = _panel.InverseTransformPoint(tip);
                        float height = -p.z - TipRadius;
                        bool inside = On(b, p.x, p.y);
                        hover |= inside && height > PressTracker.PressAt && height < 0.05f;
                        if (b.Fingers[i].Step(height, inside)) Press(b);
                    }
                    else b.Fingers[i].Step(0, false);
                }
                bool usable = !_session.Busy || b.Label == "Stop";
                Paint(b.Body, Time.unscaledTime < b.LitUntil ? new Color(0.56f, 0.89f, 0.91f) : !usable ? new Color(0.12f, 0.12f, 0.14f)
                    : hover ? new Color(0.30f, 0.45f, 0.50f) : new Color(0.24f, 0.25f, 0.29f));
            }
            _status.text = StatusLine;
            if (_pointers.Status == _lastTracking) return;
            _tracking.text = _lastTracking = _pointers.Status;
            Note(_lastTracking);
        }

        static bool On(Button b, float x, float y) => Mathf.Abs(x - b.At.x) <= ButtonW / 2f && Mathf.Abs(y - b.At.y) <= ButtonH / 2f;

        // Shows where this side's finger is and where it points, and presses on a pinch or trigger.
        Button Point(int i)
        {
            var s = _pointers.Sides[i];
            _tipDots[i].gameObject.SetActive(s.Tip.HasValue);
            bool touching = false;
            if (s.Tip is Vector3 tip)
            {
                _tipDots[i].position = tip;
                // Close to the panel you touch it; a ray as well would press something else.
                touching = -_panel.InverseTransformPoint(tip).z < 0.08f;
            }

            Button over = null;
            bool hit = false;
            if (s.HasRay && !touching)
            {
                var from = _panel.InverseTransformPoint(s.From);
                var to = _panel.InverseTransformPoint(s.From + s.Along);
                hit = PanelRay.Hit(new System.Numerics.Vector3(from.x, from.y, from.z), new System.Numerics.Vector3(to.x - from.x, to.y - from.y, to.z - from.z), out float x, out float y)
                    && Mathf.Abs(x) < 0.28f && y < Top && y > Bottom;
                if (hit)
                {
                    _rayDots[i].position = _panel.TransformPoint(new Vector3(x, y, -0.004f));
                    foreach (var b in _buttons) if (On(b, x, y)) over = b;
                }
            }
            _rayDots[i].gameObject.SetActive(hit);
            if (s.Held && !_wasHeld[i] && over != null && !_anchor.Touching) Press(over);
            _wasHeld[i] = s.Held;
            return over;
        }

        string StatusLine => (_link.HasOutput ? _link.OutputName : "No MIDI port") + "  |  "
            + (_session.Device < 0 ? "SY55 not found" : _session.Current == null ? "SY55" : _session.Current.Name) + "  |  " + _session.Doing;

        void Press(Button b)
        {
            if (_session.Busy && b.Label != "Stop") return;
            b.LitUntil = Time.unscaledTime + 0.15f;
            b.Do();
        }

        // Low and close, tipped back.
        void Place()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                if (!_cameraMissing) Note("No camera tagged MainCamera: the panel can't be placed.");
                _cameraMissing = true;
                return;
            }
            var h = cam.transform.position;
            _prompt.text = _anchor.Prompt ?? "";
            var ahead = h + cam.transform.forward * 0.6f + Vector3.up * 0.09f; // a little above where you look
            _prompt.transform.SetPositionAndRotation(ahead, Quaternion.LookRotation(ahead - h, Vector3.up));
            if (_anchor.Synth != null)
            {
                // Above the back of the synth, facing you as you were when it was placed.
                if (_ridesOn != _anchor.Synth)
                {
                    _ridesOn = _anchor.Synth;
                    _onSynth = new Vector3(0, _height, 0.26f);
                    _faceOnSynth = Quaternion.Inverse(_ridesOn.rotation) * Quaternion.LookRotation(_ridesOn.TransformPoint(_onSynth) - h, Vector3.up);
                }
                _panel.SetPositionAndRotation(_ridesOn.TransformPoint(_onSynth), _ridesOn.rotation * _faceOnSynth);
                return;
            }
            if (_ridesOn is object) { _ridesOn = null; _keeper.Restart(); }
            var f = cam.transform.forward;
            bool move = _keeper.Step(Time.realtimeSinceStartupAsDouble, new System.Numerics.Vector3(h.x, h.y, h.z), new System.Numerics.Vector3(f.x, f.y, f.z));
            if (_keeper.Reason != null)
                Note("Panel came to you: " + _keeper.Reason + ". Head at " + h.x.ToString("0.00") + ", " + h.y.ToString("0.00") + ", " + h.z.ToString("0.00") + ", camera " + cam.name + ".");
            if (!move) return;
            var at = new Vector3(_keeper.Position.X, _keeper.Position.Y, _keeper.Position.Z);
            _panel.SetPositionAndRotation(at, Quaternion.LookRotation(at - h, Vector3.up));
        }

        void OnApplicationPause(bool paused)
        {
            if (_file == null) return; // Unity also calls this before Start
            Note(paused ? "App paused." : "App resumed.");
            if (!paused) _keeper.Restart(); // headset back on: come to where you are now
        }

        void OnApplicationQuit() => Note("App closing.");

        void Write(string line)
        {
            Note(line);
            _lines.Add(line);
            if (_lines.Count > LogLines) _lines.RemoveAt(0);
            if (_log != null) _log.text = string.Join("\n", _lines);
        }

        /// <summary>For the file and Unity's console only, not the panel.</summary>
        void Note(string line)
        {
            Debug.Log("[SynthControl] " + line);
            try { File.AppendAllText(_file, DateTime.Now.ToString("HH:mm:ss.fff ") + line + "\n"); }
            catch (IOException) { } // the panel still shows it
        }

#if UNITY_EDITOR
        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(10, 10, 620, 460));
            DrawControls();
            GUILayout.EndArea();
        }

        /// <summary>The same buttons for the mouse. Also used by the Connection Test window.</summary>
        public void DrawControls()
        {
            if (_session == null) return; // not started yet
            GUILayout.Label(StatusLine);
            for (int row = 0; row * Columns < _buttons.Count; row++)
            {
                GUILayout.BeginHorizontal();
                for (int i = row * Columns; i < Math.Min(_buttons.Count, (row + 1) * Columns); i++)
                {
                    var b = _buttons[i];
                    if (GUILayout.Button(b.Label.Replace("\n", " "), GUILayout.Height(32))) Press(b);
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(string.Join("\n", _lines));
        }
#endif
    }
}
