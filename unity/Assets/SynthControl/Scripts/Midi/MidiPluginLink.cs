using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using jp.kshoji.unity.midi;
using UnityEngine;

namespace SynthControl.Midi
{
    /// <summary>
    /// The only file that touches the MIDI plugin (kshoji, Asset Store). Bluetooth and USB look the
    /// same from here on. Incoming sysex is taken from every input, outgoing goes to the chosen output.
    /// </summary>
    public class MidiPluginLink : MonoBehaviour, IMidiDeviceEventHandler, IMidiSystemExclusiveEventHandler
    {
        static readonly string[] Preferred = { "WIDI", "H4MIDI", "U6MIDI", "CME" };

        readonly List<string> _outputs = new List<string>();
        readonly List<string> _inputs = new List<string>();
        string _output, _noteOn;

        public event Action<byte[]> Received;
        public event Action<string> Log;
        /// <summary>The port that messages go to is another one, or gone.</summary>
        public event Action OutputChanged;

        public bool Started { get; private set; }
        public bool HasOutput => _output != null;
        public int Inputs => _inputs.Count;
        public string OutputName => _output == null ? "none" : NameOf(_output);

        void Awake()
        {
            MidiManager.Instance.RegisterEventHandleObject(gameObject);
            MidiManager.Instance.InitializeMidi(() =>
            {
                Started = true;
                Log?.Invoke("MIDI is ready.");
            });
        }

        void OnDestroy() => MidiManager.Instance.TerminateMidi();

        /// <summary>On the Quest this opens the system's own list of nearby devices.</summary>
        public void FindBluetooth()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
#if !FEATURE_ANDROID_COMPANION_DEVICE
            Log?.Invoke("This build lacks FEATURE_ANDROID_COMPANION_DEVICE, so the Quest may find nothing. Add it to the build profile.");
#endif
            Log?.Invoke("Looking for Bluetooth MIDI. Choose the WIDI device in the list.");
            MidiManager.Instance.StartScanBluetoothMidiDevices(0);
#else
            Log?.Invoke("Bluetooth search works on the headset only. On the Mac, use the U6MIDI Pro by USB.");
#endif
        }

        public void NextOutput()
        {
            if (_outputs.Count == 0) { Log?.Invoke("No MIDI output yet."); return; }
            Use(_outputs[(_outputs.IndexOf(_output) + 1) % _outputs.Count]);
        }

        public void Send(byte[] message)
        {
            if (_output != null) MidiManager.Instance.SendMidiSystemExclusive(_output, 0, message);
        }

        /// <summary>One short note on channel 1. If you hear it, messages do get out.</summary>
        public void PlayNote()
        {
            if (_output == null) { Log?.Invoke("No MIDI output yet."); return; }
            CancelInvoke(nameof(EndNote));
            EndNote();
            _noteOn = _output;
            MidiManager.Instance.SendMidiNoteOn(_noteOn, 0, 0, 60, 100);
            Invoke(nameof(EndNote), 0.6f);
            Log?.Invoke("Played middle C to " + OutputName + ".");
        }

        void EndNote()
        {
            if (_noteOn != null) MidiManager.Instance.SendMidiNoteOff(_noteOn, 0, 0, 60, 0);
            _noteOn = null;
        }

        // See BleMidiPackets.java. 20 bytes always fits; it only costs a little speed.
        void LimitPackets(string id)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            string result = "plugin not found";
            try
            {
                var plugins = typeof(MidiManager).GetField("midiPlugins", hidden)?.GetValue(MidiManager.Instance) as IEnumerable;
                if (plugins != null)
                    foreach (var p in plugins)
                        if (p.GetType().GetField("bleMidiPlugin", hidden)?.GetValue(p) is AndroidJavaObject ble)
                            using (var fix = new AndroidJavaClass("net.olivetreedesign.synthcontrol.BleMidiPackets"))
                                result = fix.CallStatic<string>("limit", ble, id, 20);
            }
            catch (Exception e) { result = "failed: " + e.Message; }
            Log?.Invoke("Bluetooth packet size: " + result + ".");
#endif
        }

        void Use(string id)
        {
            _output = id;
            Log?.Invoke("Sending to: " + OutputName);
            OutputChanged?.Invoke();
        }

        static string NameOf(string id)
        {
            string name = MidiManager.Instance.GetDeviceName(id);
            return string.IsNullOrEmpty(name) ? id : name;
        }

        static bool IsPreferred(string id)
        {
            string name = NameOf(id).ToUpperInvariant();
            foreach (var p in Preferred) if (name.Contains(p)) return true;
            return false;
        }

        public void OnMidiInputDeviceAttached(string deviceId)
        {
            if (!_inputs.Contains(deviceId)) _inputs.Add(deviceId);
            Log?.Invoke("Input: " + NameOf(deviceId));
        }

        public void OnMidiInputDeviceDetached(string deviceId)
        {
            _inputs.Remove(deviceId);
            Log?.Invoke("Input gone.");
        }

        public void OnMidiOutputDeviceAttached(string deviceId)
        {
            if (!_outputs.Contains(deviceId)) _outputs.Add(deviceId);
            Log?.Invoke("Output: " + NameOf(deviceId));
            LimitPackets(deviceId);
            if (_output == null || (IsPreferred(deviceId) && !IsPreferred(_output))) Use(deviceId);
        }

        public void OnMidiOutputDeviceDetached(string deviceId)
        {
            _outputs.Remove(deviceId);
            Log?.Invoke("Output gone.");
            if (_output != deviceId) return;
            _output = null;
            if (_outputs.Count > 0) Use(_outputs[0]);
            else OutputChanged?.Invoke();
        }

        public void OnMidiSystemExclusive(string deviceId, int group, byte[] systemExclusive) => Received?.Invoke(systemExclusive);
    }
}
