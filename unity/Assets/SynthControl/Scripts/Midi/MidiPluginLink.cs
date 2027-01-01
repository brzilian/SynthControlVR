using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using jp.kshoji.unity.midi;
using SynthControl.Core;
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
        string _output, _noteOn, _senderFor;
        AndroidJavaClass _sender;
        BlePacketReader _reader;
        const string JavaPackage = "net.olivetreedesign.synthcontrol.";

        public event Action<byte[]> Received;
        public event Action<string> Log;
        /// <summary>The port that messages go to is another one, or gone.</summary>
        public event Action OutputChanged;

        public bool Started { get; private set; }
        public bool HasOutput => _output != null;
        public int Inputs => _inputs.Count;
        public string OutputName => _output == null ? "none" : NameOf(_output);

        // The device that worked last time, so that nobody has to choose it at every start.
        const string Known = "known device", AddressKey = "SynthControl.BluetoothAddress", NameKey = "SynthControl.BluetoothName";
        float _tryAt = 2f;
        bool _random = true, _saved;
        int _tries;

        /// <summary>Messages can leave now. HasOutput alone may mean that Bluetooth is still connecting.</summary>
        public bool Ready => _output != null && (_output != _senderFor || _sender.CallStatic<bool>("ready"));
        /// <summary>It knows a Bluetooth device and is trying to reach it.</summary>
        public bool Trying => _output == null && _senderFor == Known;
        /// <summary>It has tried for long enough that something else probably has the device.</summary>
        public bool Waiting => Trying && _tries > 2;

        void Awake()
        {
            MidiManager.Instance.RegisterEventHandleObject(gameObject);
            MidiManager.Instance.InitializeMidi(() =>
            {
                Started = true;
                Log?.Invoke("MIDI is ready.");
            });
        }

        void OnDestroy()
        {
            CloseSender(null);
            MidiManager.Instance.TerminateMidi();
        }

        /// <summary>On the Quest this opens the system's own list of nearby devices.</summary>
        public void FindBluetooth()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
#if !FEATURE_ANDROID_COMPANION_DEVICE
            Log?.Invoke("This build lacks FEATURE_ANDROID_COMPANION_DEVICE, so the Quest may find nothing. Add it to the build profile.");
#endif
            // A connected device doesn't show up in the list.
            CloseSender(Known);
            _tryAt = Time.realtimeSinceStartup + 60f;
            Log?.Invoke("Looking for Bluetooth MIDI. Choose the WIDI device in the list.");
            MidiManager.Instance.StartScanBluetoothMidiDevices(0);
#else
            Log?.Invoke("This button is for the headset. On the Mac, connect Bluetooth in Audio MIDI Setup, then it shows up here as a port.");
#endif
        }

        /// <summary>Pairs with the Bluetooth device that messages go to. False if there is nothing to pair.</summary>
        public bool Pair() => _senderFor != null && _output == _senderFor && _sender.CallStatic<bool>("pair");

        public void NextOutput()
        {
            if (_outputs.Count == 0) { Log?.Invoke("No MIDI output yet."); return; }
            Use(_outputs[(_outputs.IndexOf(_output) + 1) % _outputs.Count]);
        }

        public void Send(byte[] message)
        {
            if (_output != null && !SentDirectly(message) && _output != Known) MidiManager.Instance.SendMidiSystemExclusive(_output, 0, message);
        }

        /// <summary>One short note on channel 1. If you hear it, messages do get out.</summary>
        public void PlayNote()
        {
            if (_output == null) { Log?.Invoke("No MIDI output yet."); return; }
            CancelInvoke(nameof(EndNote));
            EndNote();
            _noteOn = _output;
            if (!SentDirectly(0x90, 60, 100) && _noteOn != Known) MidiManager.Instance.SendMidiNoteOn(_noteOn, 0, 0, 60, 100);
            Invoke(nameof(EndNote), 0.6f);
            Log?.Invoke("Played middle C to " + OutputName + ".");
        }

        void EndNote()
        {
            if (_noteOn != null && !SentDirectly(0x80, 60, 0) && _noteOn != Known) MidiManager.Instance.SendMidiNoteOff(_noteOn, 0, 0, 60, 0);
            _noteOn = null;
        }

        // Bluetooth goes out over our own connection, because on the Quest nothing the plugin sends
        // comes out: see BleMidiSender.java. We receive over it too. The plugin still finds the device.
        void OpenSender(string id)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            try
            {
                var plugins = typeof(MidiManager).GetField("midiPlugins", hidden)?.GetValue(MidiManager.Instance) as IEnumerable;
                if (plugins == null) { Log?.Invoke("Bluetooth: the plugin has changed, so our own sender can't start."); return; }
                foreach (var p in plugins)
                {
                    if (!(p.GetType().GetField("bleMidiPlugin", hidden)?.GetValue(p) is AndroidJavaObject ble)) continue;
                    using (var packets = new AndroidJavaClass(JavaPackage + "BleMidiPackets"))
                    {
                        string result = packets.CallStatic<string>("limit", ble, id, 20);
                        if (result == "not a Bluetooth output") continue;
                        Log?.Invoke("Bluetooth packet size: " + result + ".");
                    }
                    CloseSender(Known);
                    if (_sender == null) _sender = new AndroidJavaClass(JavaPackage + "BleMidiSender");
                    using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                        _sender.CallStatic("open", ble, id, activity);
                    _senderFor = id;
                    _reader = new BlePacketReader();
                    _saved = false;
                }
            }
            catch (Exception e) { Log?.Invoke("Bluetooth sender failed: " + e.Message); }
#endif
        }

        void CloseSender(string id)
        {
            if (_senderFor == null || (id != null && id != _senderFor)) return;
            bool known = _senderFor == Known;
            _senderFor = null;
            _sender?.CallStatic("close");
            if (known) Drop(Known);
        }

        // Connects to the device of last time, again and again until it is free.
        void TryKnown()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string address = PlayerPrefs.GetString(AddressKey, "");
            if (address == "" || !Started || Time.realtimeSinceStartup < _tryAt || (_senderFor != null && _senderFor != Known)) return;
            if (_sender == null) _sender = new AndroidJavaClass(JavaPackage + "BleMidiSender");
            if (_senderFor == Known && !_sender.CallStatic<bool>("idle")) return;
            Drop(Known);
            _tryAt = Time.realtimeSinceStartup + 3f;
            _random = !_random;
            if (++_tries == 1) Log?.Invoke("Bluetooth: connecting to " + PlayerPrefs.GetString(NameKey, "the device of last time") + ".");
            else if (Waiting && _tries % 10 == 3) Log?.Invoke("Bluetooth: no answer yet. It may be connected to another device, such as the Mac.");
            using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                _sender.CallStatic("openAddress", address, _random, activity);
            _senderFor = Known;
            _reader = new BlePacketReader();
            _saved = true;
#endif
        }

        void Drop(string id)
        {
            if (!_outputs.Remove(id) || _output != id) return;
            _output = null;
            if (_outputs.Count > 0) Use(_outputs[0]);
            else OutputChanged?.Invoke();
        }

        // Once it works: use it if it was found by its address, or remember its address if it wasn't.
        void WatchReady()
        {
            if (_senderFor == null || (_saved && _outputs.Contains(_senderFor)) || !_sender.CallStatic<bool>("ready")) return;
            if (_senderFor == Known)
            {
                _tries = 0;
                _outputs.Add(Known);
                if (_output == null || !IsPreferred(_output)) Use(Known);
                return;
            }
            _saved = true;
            string address = _sender.CallStatic<string>("address");
            if (string.IsNullOrEmpty(address)) return;
            PlayerPrefs.SetString(AddressKey, address);
            PlayerPrefs.SetString(NameKey, NameOf(_senderFor));
            PlayerPrefs.Save();
            Log?.Invoke("Bluetooth: next time it connects to this device by itself.");
        }

        // True when our own connection took the message.
        bool SentDirectly(params byte[] message) =>
            _senderFor != null && _output == _senderFor && _sender.CallStatic<bool>("send", (object)Array.ConvertAll(message, b => unchecked((sbyte)b)));

        void Update()
        {
            TryKnown();
            if (_senderFor == null) return;
            for (string line = _sender.CallStatic<string>("poll"); !string.IsNullOrEmpty(line); line = _sender.CallStatic<string>("poll"))
                Log?.Invoke("Bluetooth: " + line + ".");
            WatchReady();
            if (_senderFor == null) return;
            var came = _sender.CallStatic<sbyte[]>("receive");
            for (int i = 0; came != null && i + 2 <= came.Length; )
            {
                var packet = new byte[(byte)came[i] << 8 | (byte)came[i + 1]];
                Buffer.BlockCopy(came, i + 2, packet, 0, packet.Length);
                i += 2 + packet.Length;
                var midi = _reader.Read(packet);
                if (midi.Length > 0) Received?.Invoke(midi);
            }
        }

        // Our own connection hears the Bluetooth device too, and everything must arrive just once.
        bool HeardDirectly(string id) => _senderFor != null && NameOf(id) == NameOf(_senderFor) && _sender.CallStatic<bool>("ready");

        void Use(string id)
        {
            _output = id;
            Log?.Invoke("Sending to: " + OutputName);
            OutputChanged?.Invoke();
        }

        static string NameOf(string id)
        {
            if (id == Known) return PlayerPrefs.GetString(NameKey, "Bluetooth");
            string name = MidiManager.Instance.GetDeviceName(id);
            if (string.IsNullOrEmpty(name)) name = id;
#if UNITY_EDITOR
            // The Mac calls an interface's ports just "Port 1", so say whose port it is.
            foreach (string more in new[] { MidiManager.Instance.GetProductId(id), MidiManager.Instance.GetVendorId(id) })
                if (!string.IsNullOrEmpty(more) && !name.Contains(more)) name += " / " + more;
#endif
            return name;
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
            OpenSender(deviceId);
            if (_output == null || (IsPreferred(deviceId) && !IsPreferred(_output))) Use(deviceId);
        }

        public void OnMidiOutputDeviceDetached(string deviceId)
        {
            _outputs.Remove(deviceId);
            CloseSender(deviceId);
            Log?.Invoke("Output gone.");
            if (_output != deviceId) return;
            _output = null;
            if (_outputs.Count > 0) Use(_outputs[0]);
            else OutputChanged?.Invoke();
        }

        public void OnMidiSystemExclusive(string deviceId, int group, byte[] systemExclusive)
        {
            if (!HeardDirectly(deviceId)) Received?.Invoke(systemExclusive);
        }
    }
}
