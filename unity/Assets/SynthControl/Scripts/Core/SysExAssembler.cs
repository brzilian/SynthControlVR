using System;
using System.Collections.Generic;

namespace SynthControl.Core
{
    /// <summary>
    /// Turns whatever the MIDI link hands over into whole F0..F7 messages. A link may split a long
    /// message into pieces, so nothing here assumes that one call is one message.
    /// </summary>
    public sealed class SysExAssembler
    {
        const int Longest = 8192;
        readonly List<byte> _buffer = new List<byte>();
        bool _inside;

        public event Action<byte[]> Message;
        /// <summary>A message was cut off by another one, or never ended.</summary>
        public event Action Broken;

        public void Feed(byte[] bytes)
        {
            foreach (byte b in bytes)
            {
                if (b >= 0xF8) continue; // clock and active sensing may sit inside a message
                if (b == 0xF0)
                {
                    if (_inside) Broken?.Invoke();
                    _buffer.Clear();
                    _buffer.Add(b);
                    _inside = true;
                }
                else if (!_inside) continue;
                else if (b == 0xF7)
                {
                    _buffer.Add(b);
                    _inside = false;
                    Message?.Invoke(_buffer.ToArray());
                }
                else if (b >= 0x80 || _buffer.Count >= Longest)
                {
                    _inside = false;
                    Broken?.Invoke();
                }
                else _buffer.Add(b);
            }
        }

        public void Reset()
        {
            _buffer.Clear();
            _inside = false;
        }
    }
}
