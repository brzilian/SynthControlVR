using System;
using System.Text;

namespace SynthControl.Core
{
    public enum VoiceProblem { None, NotAVoice, BadLength, BadChecksum }

    /// <summary>
    /// One SY55 voice, kept as the bytes the synth sent. Everything the app doesn't know about
    /// goes back to the synth untouched. The layout is from Yamaha's SY55 MIDI Data Format.
    /// </summary>
    public sealed class Sy55Voice
    {
        public const byte Internal = 0x00, EditBuffer = 0x7F;
        const string Id = "LM  8103VC";
        const int Prefix = 6, HeaderSize = 26;  // F0 43 0n 7A count count | id, 14 zeros, memory type and number
        const int CommonEnd = 37, ElementCommonSize = 9, ElementSize = 112, Filter1 = 27, FilterSize = 29;

        readonly byte[] _data;

        Sy55Voice(byte[] data, byte memoryType)
        {
            _data = data;
            MemoryType = memoryType;
        }

        /// <summary>Where the synth said it came from.</summary>
        public byte MemoryType { get; }

        /// <summary>1, 2 or 4. 0 for a drum voice, which has no filters.</summary>
        public int Elements => ElementsOf(_data[0]);
        public string Name => Encoding.ASCII.GetString(_data, 1, 10).TrimEnd();

        static int ElementsOf(byte mode) => mode == 5 ? 1 : mode == 6 ? 2 : mode == 7 ? 4 : 0;

        static int SizeOf(byte mode)
        {
            int n = ElementsOf(mode);
            if (n > 0) return CommonEnd + n * (ElementCommonSize + ElementSize);
            return mode == 10 ? CommonEnd + 61 * 9 : -1;
        }

        public static VoiceProblem TryParse(byte[] m, out Sy55Voice voice)
        {
            voice = null;
            if (m.Length < Prefix + Id.Length || m[0] != 0xF0 || m[1] != 0x43 || (m[2] & 0xF0) != 0 || m[3] != 0x7A) return VoiceProblem.NotAVoice;
            for (int i = 0; i < Id.Length; i++) if (m[Prefix + i] != Id[i]) return VoiceProblem.NotAVoice;

            int count = m[4] * 128 + m[5];
            if (m.Length != count + 8 || count <= HeaderSize) return VoiceProblem.BadLength;
            int sum = 0;
            for (int i = Prefix; i <= Prefix + count; i++) sum += m[i]; // the checksum itself is the last one
            if ((sum & 0x7F) != 0) return VoiceProblem.BadChecksum;

            var data = new byte[count - HeaderSize];
            Array.Copy(m, Prefix + HeaderSize, data, 0, data.Length);
            if (data.Length != SizeOf(data[0])) return VoiceProblem.BadLength;
            voice = new Sy55Voice(data, m[30]);
            return VoiceProblem.None;
        }

        /// <summary>The whole voice, addressed to the edit buffer. It never addresses a stored voice.</summary>
        public byte[] ToEditBuffer(int device)
        {
            int count = HeaderSize + _data.Length;
            var m = new byte[count + 8];
            m[0] = 0xF0; m[1] = 0x43; m[2] = (byte)device; m[3] = 0x7A;
            m[4] = (byte)(count >> 7); m[5] = (byte)(count & 0x7F);
            for (int i = 0; i < Id.Length; i++) m[Prefix + i] = (byte)Id[i];
            m[30] = EditBuffer;
            Array.Copy(_data, 0, m, Prefix + HeaderSize, _data.Length);
            int sum = 0;
            for (int i = Prefix; i < Prefix + count; i++) sum += m[i];
            m[Prefix + count] = (byte)(-sum & 0x7F);
            m[m.Length - 1] = 0xF7;
            return m;
        }

        public static byte[] Request(int device, byte memoryType, int number = 0)
        {
            var m = new byte[31];
            m[0] = 0xF0; m[1] = 0x43; m[2] = (byte)(0x20 | device); m[3] = 0x7A;
            for (int i = 0; i < Id.Length; i++) m[4 + i] = (byte)Id[i];
            m[28] = memoryType; m[29] = (byte)number;
            m[30] = 0xF7;
            return m;
        }

        public Sy55Voice Copy() => new Sy55Voice((byte[])_data.Clone(), MemoryType);

        /// <summary>How many of the bytes differ, or -1 if the voices have a different number of elements.</summary>
        public int DifferenceFrom(Sy55Voice other)
        {
            if (other._data.Length != _data.Length) return -1;
            int n = 0;
            for (int i = 0; i < _data.Length; i++) if (_data[i] != other._data[i]) n++;
            return n;
        }

        /// <summary>What differs, in words: this voice's value first. For the log.</summary>
        public string DifferencesFrom(Sy55Voice other, int most = 6)
        {
            var found = new System.Collections.Generic.List<string>();
            for (int i = 0; i < Math.Min(_data.Length, other._data.Length) && found.Count < most; i++)
                if (_data[i] != other._data[i]) found.Add(Describe(i) + " " + _data[i] + ", expected " + other._data[i]);
            return string.Join("; ", found);
        }

        string Describe(int at)
        {
            for (int e = 0; e < Elements; e++)
                for (int f = 0; f < 2; f++)
                    if (at == FilterAt(e, f) + 1) return "E" + (e + 1) + " cutoff " + (f + 1);
            return "byte " + at;
        }

        int FilterAt(int element, int filter)
        {
            if (element < 0 || element >= Elements || filter < 0 || filter > 1) throw new ArgumentOutOfRangeException();
            return CommonEnd + Elements * ElementCommonSize + element * ElementSize + Filter1 + filter * FilterSize;
        }

        // ---- the filter section, by Yamaha's parameter numbers

        public const int Type = 0x00, CutoffNumber = 0x01, Mode = 0x02, Rate1 = 0x03, Level0 = 0x09, LastSimple = 0x10;
        /// <summary>One value for both filters. Filter 0 is used for these.</summary>
        public const int Resonance = 0x32, Velocity = 0x33, ModAmount = 0x34;
        public const int Thru = 0, LowPass = 1, HighPass = 2;
        public const int ByEg = 0, ByLfo = 1, ByEgAndVelocity = 2;

        int At(int element, int filter, int number)
        {
            if (number >= Resonance && number <= ModAmount) return FilterAt(element, 0) + 2 * FilterSize + number - Resonance;
            if (number >= 0 && number <= LastSimple) return FilterAt(element, filter) + number;
            throw new ArgumentOutOfRangeException();
        }

        public int Get(int element, int filter, int number) => _data[At(element, filter, number)];

        /// <summary>Changes the copy held here and returns the message that does the same on the synth.</summary>
        public byte[] Set(int device, int element, int filter, int number, int value)
        {
            if (number >= Resonance) filter = 0;
            _data[At(element, filter, number)] = (byte)value;
            return new byte[] { 0xF0, 0x43, (byte)(0x10 | device), 0x35, 0x09, (byte)(filter << 6 | element << 4), 0, (byte)number, 0, (byte)value, 0xF7 };
        }

        /// <summary>The highest value that the synth takes here now.</summary>
        public int Highest(int element, int filter, int number)
        {
            if (number == Type) return filter == 0 ? HighPass : LowPass;
            if (number == CutoffNumber) return Get(element, filter, Type) == HighPass ? 114 : 127;
            if (number == Mode) return 2;
            if (number >= Rate1 && number < Level0) return 63;
            return number == Resonance ? 99 : 127;
        }

        /// <summary>Velocity and mod amount are kept as 0 to 7, and 8 to 15 for 0 to -7.</summary>
        public static int Signed(int raw) => raw < 8 ? raw : 8 - raw;
        public static int Raw(int signed) => signed >= 0 ? signed : 8 - signed;

        /// <summary>Takes over a change made on the synth itself. False if it isn't about a filter.</summary>
        public bool Follow(byte[] m)
        {
            if (m.Length != 11 || m[3] != 0x35 || m[4] != 0x09) return false;
            int element = m[5] >> 4 & 3, filter = m[5] >> 6 & 1, number = m[7];
            if (element >= Elements) return false;
            if (number <= LastSimple || (number >= Resonance && number <= ModAmount)) _data[At(element, filter, number)] = m[9];
            else if (number <= 0x14) _data[FilterAt(element, filter) + number] = m[9];
            else if (number <= 0x18) // these take two bytes
            {
                int at = FilterAt(element, filter) + 21 + 2 * (number - 0x15);
                _data[at] = m[8];
                _data[at + 1] = m[9];
            }
            else return false;
            return true;
        }

        /// <summary>The changes that turn this voice into the other one, or null if they aren't all in the filters.</summary>
        public System.Collections.Generic.List<(int Element, int Filter, int Number, int Value)> ChangesTo(Sy55Voice other)
        {
            if (other._data.Length != _data.Length || Elements == 0) return DifferenceFrom(other) == 0 ? new System.Collections.Generic.List<(int, int, int, int)>() : null;
            var changes = new System.Collections.Generic.List<(int, int, int, int)>();
            for (int e = 0; e < Elements; e++)
            {
                for (int f = 0; f < 2; f++)
                    for (int n = 0; n <= LastSimple; n++)
                        if (Get(e, f, n) != other.Get(e, f, n)) changes.Add((e, f, n, other.Get(e, f, n)));
                for (int n = Resonance; n <= ModAmount; n++)
                    if (Get(e, 0, n) != other.Get(e, 0, n)) changes.Add((e, 0, n, other.Get(e, 0, n)));
            }
            return changes.Count == DifferenceFrom(other) ? changes : null;
        }

        /// <summary>False when the filter is set to THRU, so its cutoff can't be heard.</summary>
        public bool FilterIsOn(int element, int filter) => _data[FilterAt(element, filter)] != 0;

        public int Cutoff(int element, int filter) => _data[FilterAt(element, filter) + 1];

        /// <summary>Changes the copy held here and returns the message that does the same on the synth.</summary>
        public byte[] SetCutoff(int device, int element, int filter, int value)
        {
            value = Math.Max(0, Math.Min(127, value));
            _data[FilterAt(element, filter) + 1] = (byte)value;
            return new byte[] { 0xF0, 0x43, (byte)(0x10 | device), 0x35, 0x09, (byte)(filter << 6 | element << 4), 0, 0x01, 0, (byte)value, 0xF7 };
        }
    }
}
