using System;
using System.Collections.Generic;
using System.IO;
using SynthControl.Core;
using SynthControl.Midi;
using TMPro;
using UnityEngine;

namespace SynthControl.Test
{
    /// <summary>
    /// Milestone 1. Put this on an empty object: it makes the rest. One plain panel with ten buttons
    /// and a log. In the Editor the same buttons are drawn in the Game view for the mouse.
    /// </summary>
    public class ConnectionTest : MonoBehaviour
    {
        [Tooltip("A URP Lit material. Fills in by itself.")]
        public Material material;

        const float ButtonW = 0.078f, ButtonH = 0.042f, Gap = 0.012f, TipRadius = 0.007f;
        const int Columns = 5, LogLines = 11;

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
        HandTips _hands;
        Transform _panel;
        TextMeshPro _status, _log;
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

        void Start()
        {
            _file = Path.Combine(Application.persistentDataPath, "connection-test.txt");
            _props = new MaterialPropertyBlock();
            _hands = gameObject.AddComponent<HandTips>();
            // Made switched off, so that its log is connected before it starts.
            var midi = new GameObject("MIDI");
            midi.SetActive(false);
            _link = midi.AddComponent<MidiPluginLink>();
            _session = new Sy55Session(_link.Send);
            _session.Log += Write;
            _link.Log += Write;
            _link.Received += _session.Receive;
            _link.OutputChanged += _session.Forget;

            Add("Find\nBluetooth", _link.FindBluetooth);
            Add("Next port", _link.NextOutput);
            Add("Find SY55", _session.FindSynth);
            Add("Read voice", _session.Read);
            Add("Stop", _session.Stop);
            Add("Cutoff -", () => _session.Nudge(-8));
            Add("Cutoff +", () => _session.Nudge(8));
            Add("Sweep", _session.Sweep);
            Add("Restore", _session.Restore);
            Add("Read x100", _session.Soak);
            BuildPanel();
            Write("Connection test started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ".");
            midi.SetActive(true);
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
        void BuildPanel()
        {
            _panel = new GameObject("Panel").transform;
            Block("Back", new Vector3(0, 0, 0.012f), new Vector3(0.50f, 0.34f, 0.008f), new Color(0.07f, 0.07f, 0.09f));
            _status = Label("Status", new Vector3(0, 0.146f, 0), new Vector2(0.46f, 0.02f), 0.006f, TextAlignmentOptions.Left);
            _log = Label("Log", new Vector3(0, 0.045f, 0), new Vector2(0.46f, 0.165f), 0.005f, TextAlignmentOptions.BottomLeft);
            foreach (var b in _buttons)
            {
                b.Body = Block(b.Label, new Vector3(b.At.x, b.At.y, 0.004f), new Vector3(ButtonW, ButtonH, 0.008f), Color.gray);
                Label(b.Label, new Vector3(b.At.x, b.At.y, -0.001f), new Vector2(ButtonW, ButtonH), 0.005f, TextAlignmentOptions.Center).text = b.Label;
            }
        }

        Renderer Block(string label, Vector3 at, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = label;
            go.transform.SetParent(_panel, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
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
            foreach (var b in _buttons)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (_hands.Tips[i] is Vector3 tip)
                    {
                        var p = _panel.InverseTransformPoint(tip);
                        bool inside = Mathf.Abs(p.x - b.At.x) <= ButtonW / 2f && Mathf.Abs(p.y - b.At.y) <= ButtonH / 2f;
                        if (b.Fingers[i].Step(-p.z - TipRadius, inside)) Press(b);
                    }
                    else b.Fingers[i].Step(0, false);
                }
                bool usable = !_session.Busy || b.Label == "Stop";
                Paint(b.Body, Time.unscaledTime < b.LitUntil ? new Color(0.56f, 0.89f, 0.91f) : usable ? new Color(0.24f, 0.25f, 0.29f) : new Color(0.12f, 0.12f, 0.14f));
            }
            _status.text = StatusLine;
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
            GUILayout.Label(StatusLine);
            for (int row = 0; row < 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int i = 0; i < Columns; i++)
                {
                    var b = _buttons[row * Columns + i];
                    if (GUILayout.Button(b.Label.Replace("\n", " "), GUILayout.Height(32))) Press(b);
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(string.Join("\n", _lines));
            GUILayout.EndArea();
        }
#endif
    }
}
