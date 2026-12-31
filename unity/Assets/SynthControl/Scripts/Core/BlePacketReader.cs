using System.Collections.Generic;

namespace SynthControl.Core
{
    /// <summary>
    /// Takes the sysex out of Bluetooth MIDI packets. Each packet starts with a time stamp byte, and one
    /// more comes before every status byte. Notes and the rest are left out: only the status passes, so
    /// that a cut off sysex is noticed.
    /// </summary>
    public sealed class BlePacketReader
    {
        readonly List<byte> _out = new List<byte>();
        bool _inside;

        public byte[] Read(byte[] packet)
        {
            _out.Clear();
            int i = packet.Length > 0 && packet[0] >= 0x80 ? 1 : 0;
            while (i < packet.Length)
            {
                byte b = packet[i++];
                bool last = i == packet.Length;
                if (b < 0x80)
                {
                    if (_inside) _out.Add(b);
                    continue;
                }
                // F7 can be a time stamp too, but then a status follows. This one lacks its stamp.
                if (_inside && b == 0xF7 && (last || packet[i] < 0x80)) { End(b); continue; }
                if (last || packet[i] < 0x80) continue; // the stamp of more data for the last status
                byte status = packet[i++];
                if (status >= 0xF8) continue; // clock and active sensing may sit inside a sysex
                if (status == 0xF0) { _inside = true; _out.Add(status); }
                else End(status);
            }
            return _out.ToArray();
        }

        void End(byte status)
        {
            _inside = false;
            _out.Add(status);
        }
    }
}
