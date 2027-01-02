using System;
using System.Collections;
using System.Collections.Generic;

namespace SynthControl.Core
{
    /// <summary>
    /// The connection test's logic, without Unity: finds the SY55, reads its voice, moves the
    /// cutoff and checks the result. Call Tick every frame and Receive with every incoming sysex.
    /// One job runs at a time. It only ever writes to the edit buffer.
    /// </summary>
    public sealed partial class Sy55Session
    {
        public const double ReadTimeout = 2.0, BetweenReads = 0.12, SendInterval = 1.0 / 30.0;
        public const int SoakReads = 100;
        const int FirstTries = 4;

        readonly Action<byte[]> _send;
        readonly SysExAssembler _in = new SysExAssembler();
        readonly List<double> _times = new List<double>();
        IEnumerator _job;
        double _now;
        int _likely; // the device number that answered last, or the SY55's usual one

        // What came in since the last request.
        Sy55Voice _answer;
        VoiceProblem _problem;
        bool _broken;
        int _cameIn; // bytes
        bool _agreed; // the last read back matched

        public Sy55Session(Action<byte[]> send)
        {
            _send = send;
            _in.Message += OnMessage;
            _in.Broken += () => _broken = true;
        }

        public event Action<string> Log;
        /// <summary>A search ended without an answer.</summary>
        public event Action NotFound;

        /// <summary>The device number the SY55 answered on, 0 to 15, or -1.</summary>
        public int Device { get; private set; } = -1;
        /// <summary>The voice as it should now be on the synth.</summary>
        public Sy55Voice Current { get; private set; }
        /// <summary>The voice as it was at the last Read, for Restore.</summary>
        public Sy55Voice Original { get; private set; }
        public bool Busy => _job != null && !_quiet;
        public string Doing { get; private set; } = "Ready";

        public int Good { get; private set; }
        public int BadData { get; private set; }
        public int NoAnswer { get; private set; }
        public double MedianMs { get; private set; }
        public double SlowestMs { get; private set; }

        public void Receive(byte[] bytes)
        {
            _cameIn += bytes.Length;
            foreach (byte b in bytes)
                if (b >= 0xC0 && b <= 0xCF) ReadSoon(0.4, true); // another voice was chosen on the synth
            _in.Feed(bytes);
        }

        public void Tick(double now)
        {
            _now = now;
            if (_job != null && !_job.MoveNext())
            {
                _job = null;
                _quiet = false;
                Doing = "Ready";
            }
            TickEdits();
        }

        public void Stop()
        {
            if (!Busy) return;
            _job = null;
            Doing = "Ready";
            Say("Stopped.");
        }

        /// <summary>Another port or a new connection: whatever was known may no longer be true.</summary>
        public void Forget()
        {
            _job = null;
            _quiet = false;
            Doing = "Ready";
            Device = -1;
            Current = Original = null;
            _in.Reset();
            ForgetEdits();
            VoiceChanged?.Invoke();
        }

        public void FindSynth() => Run("Finding the SY55", Find());

        /// <summary>
        /// Starts afresh from the voice that plays now. While watching, that voice is known already, so nothing is
        /// sent: on the SY55 this button stopped held notes. If it is out of date, the next look puts it right.
        /// </summary>
        public void Read()
        {
            if (Busy) return;
            if (!Watch || Device < 0 || Current == null || _unanswered > 0 || _readAt >= 0) { Run("Reading the voice", ReadOnce()); return; }
            Flush();
            Say("Read: already up to date, so nothing was asked of the SY55.");
            Take(Heard);
        }

        public void Nudge(int by) => Run("Moving the cutoff", NudgeCutoff(by));
        public void Sweep() => Run("Sweeping the cutoff", SweepCutoff());
        public void Restore() => Run("Restoring the voice", RestoreVoice());
        public void Soak() => Run("Reading the voice " + SoakReads + " times", SoakTest());

        void Run(string doing, IEnumerator job)
        {
            if (Busy) return;
            if (_quiet) { _quiet = false; _in.Reset(); }
            Doing = doing;
            _job = Flatten(job);
        }

        // Lets one job wait for another, as Unity's coroutines do.
        static IEnumerator Flatten(IEnumerator job)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(job);
            while (stack.Count > 0)
            {
                if (!stack.Peek().MoveNext()) stack.Pop();
                else if (stack.Peek().Current is IEnumerator inner) stack.Push(inner);
                else yield return null;
            }
        }

        void Say(string line) => Log?.Invoke(line);

        void OnMessage(byte[] m)
        {
            var problem = Sy55Voice.TryParse(m, out var voice);
            if (problem == VoiceProblem.None) { _answer = voice; return; }
            if (problem != VoiceProblem.NotAVoice) { _problem = problem; return; }
            if (m.Length >= 5 && m[1] == 0x43 && (m[2] & 0xF0) == 0x10 && m[3] == 0x35)
            {
                if (m[4] == 0x7F) Say("The SY55 reported an error: " + Hex(m));
                else FollowSynth(m);
            }
            else
                Say("Other sysex, " + m.Length + " bytes: " + Hex(m));
        }

        static string Hex(byte[] m) => BitConverter.ToString(m, 0, Math.Min(m.Length, 16)).Replace('-', ' ');

        IEnumerator Ask(int device, byte memory, double timeout)
        {
            _answer = null;
            _problem = VoiceProblem.None;
            _broken = false;
            _cameIn = 0;
            _in.Reset();
            double asked = _now;
            _send(Sy55Voice.Request(device, memory));
            while (_answer == null && _problem == VoiceProblem.None && !_broken && _now - asked < timeout) yield return null;
            if (_answer != null) _times.Add((_now - asked) * 1000);
        }

        IEnumerator Pause(double seconds)
        {
            double until = _now + seconds;
            while (_now < until) yield return null;
        }

        /// <summary>
        /// The first request after Bluetooth connects can get lost, so the likeliest device number is asked a few
        /// times before the others. One that answers only for a stored voice is asked again for the same reason.
        /// </summary>
        IEnumerator Find()
        {
            Device = -1;
            var tries = new List<(int Device, byte Memory)>();
            for (int i = 0; i < FirstTries; i++) tries.Add((_likely, Sy55Voice.EditBuffer));
            for (int d = 0; d < 16; d++) if (d != _likely) tries.Add((d, Sy55Voice.EditBuffer));
            for (int d = 0; d < 16; d++) tries.Add((d, Sy55Voice.Internal));
            for (int i = 0; i < tries.Count; i++)
            {
                var (d, memory) = tries[i];
                Doing = "Finding the SY55, try " + (i + 1) + " of " + tries.Count;
                yield return Ask(d, memory, 1.2);
                if (_answer == null && _problem == VoiceProblem.None && !_broken) continue;
                if (_answer != null && memory == Sy55Voice.Internal)
                {
                    _answer = null;
                    for (int k = 0; k < FirstTries && _answer == null; k++) yield return Ask(d, Sy55Voice.EditBuffer, ReadTimeout);
                    if (_answer == null)
                    {
                        Say("SY55 found on device number " + (d + 1) + ".");
                        Say("It answers for stored voices but not for the edit buffer. Please report this: it changes the design.");
                        yield break;
                    }
                }
                if (_answer == null)
                {
                    Say("Something answered on device number " + (d + 1) + ", but the data was damaged. Try again.");
                    yield break;
                }
                Device = _likely = d;
                Say("SY55 found on device number " + (d + 1) + (i == 0 ? "." : ", on try " + (i + 1) + "."));
                TakeAnswer();
                yield break;
            }
            Say("No answer. Check: both MIDI cables, the SY55's Device Number isn't off, and the right port is chosen.");
            NotFound?.Invoke();
        }

        void TakeAnswer() => Take(_answer);

        void Take(Sy55Voice voice)
        {
            Original = voice;
            Current = voice.Copy();
            ForgetEdits();
            VoiceChanged?.Invoke();
            string kind = Current.Elements == 0 ? "drum voice, no filters: choose another one" : Current.Elements + (Current.Elements == 1 ? " element" : " elements");
            Say("Voice: " + Current.Name + " (" + kind + ")");
            for (int e = 0; e < Current.Elements; e++)
                Say("  E" + (e + 1) + " filter 1 cutoff " + Current.Cutoff(e, 0) + (Current.FilterIsOn(e, 0) ? "" : " (filter is THRU, so you won't hear it)"));
        }

        bool Ready(bool needsFilters)
        {
            if (Device < 0) { Say("Press Find SY55 first."); return false; }
            if (needsFilters && (Current == null || Current.Elements == 0)) { Say("Choose a normal voice on the SY55 and press Read."); return false; }
            return true;
        }

        string WhyNot => _broken ? "a message was cut off" : _problem == VoiceProblem.None ? "no answer" : _problem == VoiceProblem.BadChecksum ? "bad checksum" : "wrong length";

        IEnumerator ReadOnce()
        {
            if (!Ready(false)) yield break;
            yield return Ask(Device, Sy55Voice.EditBuffer, ReadTimeout);
            if (_answer == null) Say("Read failed: " + WhyNot + ".");
            else TakeAnswer();
        }

        IEnumerator NudgeCutoff(int by)
        {
            if (!Ready(true)) yield break;
            var values = new List<string>();
            for (int e = 0; e < Current.Elements; e++)
            {
                _send(Current.SetCutoff(Device, e, 0, Current.Cutoff(e, 0) + by));
                values.Add(Current.Cutoff(e, 0).ToString());
            }
            Say("Cutoff now " + string.Join(", ", values) + ".");
        }

        IEnumerator SweepCutoff()
        {
            if (!Ready(true)) yield break;
            int n = Current.Elements, sent = 0;
            var before = new int[n];
            for (int e = 0; e < n; e++) before[e] = Current.Cutoff(e, 0);
            for (int step = 0; step <= 128; step++)
            {
                int value = step <= 64 ? 127 - step * 2 : (step - 64) * 2 - 1;
                for (int e = 0; e < n; e++, sent++) _send(Current.SetCutoff(Device, e, 0, value));
                yield return Pause(SendInterval);
            }
            // Stop on values that nothing else would leave there, and see if the synth agrees.
            for (int e = 0; e < n; e++, sent++) _send(Current.SetCutoff(Device, e, 0, 61 + e * 7));
            yield return Pause(0.3);
            yield return Compare(sent + " changes sent");
            for (int e = 0; e < n; e++) _send(Current.SetCutoff(Device, e, 0, before[e]));
        }

        IEnumerator Compare(string what)
        {
            yield return Ask(Device, Sy55Voice.EditBuffer, ReadTimeout);
            _agreed = false;
            if (_answer == null) { Say(what + ", but reading back failed: " + WhyNot + "."); yield break; }
            int off = _answer.DifferenceFrom(Current);
            _agreed = off == 0;
            Say(off == 0 ? what + ". Read back: the SY55 agrees." : what + ". Read back: " + (off < 0 ? "a different voice" : off + " bytes differ: " + _answer.DifferencesFrom(Current)) + ".");
        }

        IEnumerator RestoreVoice()
        {
            if (!Ready(false)) yield break;
            if (Original == null) { Say("Nothing to restore yet."); yield break; }
            Current = Original.Copy();
            ForgetEdits();
            VoiceChanged?.Invoke();
            _send(Current.ToEditBuffer(Device));
            yield return Pause(0.5);
            yield return Compare("Whole voice sent");
            if (_agreed) yield break;
            yield return Pause(1.5);
            yield return Compare("Waited longer");
            if (_agreed) { Say("So the SY55 takes the voice, but slowly."); yield break; }
            // It seems to have ignored the message. Put back at least what this test can change.
            for (int e = 0; e < Current.Elements; e++) _send(Current.SetCutoff(Device, e, 0, Current.Cutoff(e, 0)));
            yield return Pause(0.3);
            yield return Compare("Cutoffs sent one by one instead");
            Say("The SY55 didn't take the whole voice. Check that it is in voice mode, and try with Bulk In Protect off (Utility, job 10).");
        }

        IEnumerator SoakTest()
        {
            if (!Ready(false)) yield break;
            Good = BadData = NoAnswer = 0;
            _times.Clear();
            Sy55Voice first = null;
            int changed = 0;
            for (int i = 0; i < SoakReads; i++)
            {
                Doing = "Read " + (i + 1) + " of " + SoakReads;
                yield return Ask(Device, Sy55Voice.EditBuffer, ReadTimeout);
                if (_answer != null)
                {
                    Good++;
                    first ??= _answer;
                    if (_answer.DifferenceFrom(first) != 0) changed++;
                }
                else
                {
                    if (_broken || _problem != VoiceProblem.None) BadData++;
                    else NoAnswer++;
                    // Nothing at all: the request got lost. Some of it: the answer did.
                    if (BadData + NoAnswer <= 20)
                        Say("Read " + (i + 1) + ": " + WhyNot + ", " + _cameIn + " of " + (first == null ? "?" : first.ToEditBuffer(0).Length.ToString()) + " bytes came in.");
                }
                yield return Pause(BetweenReads);
            }
            if (_times.Count > 0)
            {
                _times.Sort();
                MedianMs = _times[_times.Count / 2];
                SlowestMs = _times[_times.Count - 1];
            }
            Say((Good == SoakReads && changed == 0 ? "PASS" : "NOT YET") + ": " + Good + " good, " + BadData + " damaged, " + NoAnswer + " unanswered, "
                + changed + " different. Median " + MedianMs.ToString("0") + " ms, slowest " + SlowestMs.ToString("0") + " ms.");
            if (first != null && first.Elements != 4) Say("That was a " + (first.Elements == 0 ? "drum" : first.Elements + "-element") + " voice. The gate needs one with 4 elements.");
        }
    }
}
