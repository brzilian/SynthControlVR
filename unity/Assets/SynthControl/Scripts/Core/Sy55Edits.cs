using System;
using System.Collections;
using System.Collections.Generic;

namespace SynthControl.Core
{
    // The editing half of the session: live changes, undo, compare, and following the synth's own controls.
    public sealed partial class Sy55Session
    {
        const int MostUndo = 50;
        /// <summary>How long nothing may have happened before it looks again at what the SY55 plays.</summary>
        public const double LookEvery = 2.0;
        /// <summary>More bytes than this don't change by hand between two looks: it is another voice.</summary>
        const int AnotherVoice = 24;

        readonly Dictionary<(int, int, int), byte[]> _toSend = new Dictionary<(int, int, int), byte[]>();
        readonly List<Dictionary<(int E, int F, int N), int>> _undo = new List<Dictionary<(int, int, int), int>>();
        bool _newStep = true, _freshVoice;
        double _nextSend, _readAt = -1, _lookAt;
        bool _quiet; // the job is a look that nobody asked for
        int _unanswered;

        /// <summary>Another voice, or the same one with a change that didn't come from Change.</summary>
        public event Action VoiceChanged;

        public bool Comparing { get; private set; }
        /// <summary>What is on the synth now: the edit, or the voice as it was read while comparing.</summary>
        public Sy55Voice Heard => Comparing ? Original : Current;
        public bool CanEdit => Device >= 0 && !Comparing && Current != null && Current.Elements > 0;
        public bool CanUndo => CanEdit && _undo.Count > 0;
        public bool IsEdited => Current != null && Original != null && Current.DifferenceFrom(Original) != 0;
        /// <summary>A finger is on a control, so nothing may be read over its changes.</summary>
        public bool Touched { get; set; }

        /// <summary>
        /// Looks every two seconds at what the SY55 plays, because it doesn't say when another voice is chosen.
        /// </summary>
        public bool Watch { get; set; }
        /// <summary>False when it has stopped answering, as when it is switched off.</summary>
        public bool Answers => _unanswered < 3;

        /// <summary>What follows is one thing to undo, until the next call.</summary>
        public void StartStep() => _newStep = true;

        /// <summary>Changes one value, here at once and on the synth within a thirtieth of a second.</summary>
        public void Change(int element, int filter, int number, int value)
        {
            if (!CanEdit) return;
            value = Math.Max(0, Math.Min(Current.Highest(element, filter, number), value));
            int before = Current.Get(element, filter, number);
            if (value == before) return;
            DropRead();
            if (_newStep)
            {
                _undo.Add(new Dictionary<(int, int, int), int>());
                if (_undo.Count > MostUndo) _undo.RemoveAt(0);
                _newStep = false;
            }
            var step = _undo[_undo.Count - 1];
            if (!step.ContainsKey((element, filter, number))) step[(element, filter, number)] = before;
            Put(element, filter, number, value);
        }

        public void Undo()
        {
            if (!CanUndo) return;
            DropRead();
            foreach (var old in _undo[_undo.Count - 1]) Put(old.Key.E, old.Key.F, old.Key.N, old.Value);
            _undo.RemoveAt(_undo.Count - 1);
            _newStep = true;
            VoiceChanged?.Invoke();
        }

        /// <summary>Switches between the edit and the voice as it was read.</summary>
        public void Compare()
        {
            if (Device < 0 || Current == null || Original == null || (!Comparing && !IsEdited)) return;
            DropRead();
            Flush();
            var from = Heard;
            Comparing = !Comparing;
            var to = Heard;
            var changes = from.ChangesTo(to);
            var copy = from.Copy();
            // One value at a time where that is possible: the synth may cut off notes when it gets a whole voice.
            Say((Comparing ? "Compare, the voice as read: " : "Compare, back to the edit: ") + (changes == null ? "sent the whole voice."
                : "sent " + changes.Count + (changes.Count == 1 ? " value: " : " values: ") + string.Join(", ", changes.ConvertAll(c => "E" + (c.Element + 1) + " F" + (c.Filter + 1) + " n" + c.Number.ToString("X2") + "=" + c.Value)) + "."));
            if (changes == null) _send(to.ToEditBuffer(Device));
            else foreach (var c in changes) _send(copy.Set(Device, c.Element, c.Filter, c.Number, c.Value));
            _newStep = true;
            VoiceChanged?.Invoke();
        }

        void Put(int e, int f, int n, int value) => _toSend[(e, n >= Sy55Voice.Resonance ? 0 : f, n)] = Current.Set(Device, e, f, n, value);

        void Flush()
        {
            foreach (var m in _toSend.Values) _send(m);
            _toSend.Clear();
        }

        void TickEdits()
        {
            if (_toSend.Count > 0 && _now >= _nextSend)
            {
                Flush();
                _nextSend = _now + SendInterval;
                _lookAt = _now + LookEvery;
            }
            if (Touched || Busy) _lookAt = _now + LookEvery;
            if (_readAt >= 0 && _now >= _readAt && _job == null && !Touched && _toSend.Count == 0)
            {
                _readAt = -1;
                if (Device >= 0) Run("Reading the voice", ReadAgain(_freshVoice));
                _freshVoice = false;
            }
            else if (Watch && Device >= 0 && _job == null && _readAt < 0 && _toSend.Count == 0 && _now >= _lookAt)
            {
                _lookAt = _now + LookEvery;
                _job = Flatten(Look());
                _quiet = true;
            }
        }

        IEnumerator Look()
        {
            yield return Ask(Device, Sy55Voice.EditBuffer, ReadTimeout);
            _lookAt = _now + LookEvery;
            if (_answer == null)
            {
                _unanswered++;
                _lookAt += _unanswered > 3 ? 3 : 0;
                yield break;
            }
            _unanswered = 0;
            if (Touched || _toSend.Count > 0) yield break; // it may be older than what the finger just did
            if (Current == null) { TakeAnswer(); yield break; }
            int off = _answer.DifferenceFrom(Heard);
            if (off == 0) yield break;
            if (off < 0 || off > AnotherVoice || _answer.Name != Heard.Name) { Say("Another voice was chosen on the SY55."); TakeAnswer(); }
            else if (!Comparing) TakeIn();
        }

        void ForgetEdits()
        {
            _toSend.Clear();
            _undo.Clear();
            _newStep = true;
            Comparing = false;
        }

        /// <summary>The connection was gone for a while, so messages may be lost.</summary>
        public void Reconnected()
        {
            if (Current != null) ReadSoon(0.3, false);
        }

        void ReadSoon(double wait, bool fresh)
        {
            if (Device < 0) return;
            _readAt = _now + wait;
            _freshVoice |= fresh;
        }

        // An answer that was asked for before a change would bring the old value back.
        void DropRead()
        {
            if (_job == null) return;
            bool quiet = _quiet;
            _job = null;
            _quiet = false;
            Doing = "Ready";
            _in.Reset();
            _lookAt = _now + LookEvery;
            if (!quiet) ReadSoon(1, false);
        }

        void FollowSynth(byte[] m)
        {
            if (Current == null || (m[2] & 0x0F) != Device || m[4] == 0x0F) return; // 0F is about the whole synth
            _lookAt = _now + LookEvery;
            if (_quiet) DropRead();
            if (Comparing) { Comparing = false; ReadSoon(0.3, true); return; }
            if (Current.Follow(m)) VoiceChanged?.Invoke();
            else ReadSoon(0.7, false); // outside the filters: read it all, once the hand is off the control
        }

        IEnumerator ReadAgain(bool fresh)
        {
            for (int i = 0; i < 2; i++)
            {
                yield return Ask(Device, Sy55Voice.EditBuffer, ReadTimeout);
                if (_answer != null) break;
            }
            if (_answer == null) { Say("Read failed: " + WhyNot + "."); yield break; }
            if (fresh || Original == null || _answer.Name != Original.Name || _answer.Elements != Original.Elements) { TakeAnswer(); yield break; }
            TakeIn();
        }

        void TakeIn()
        {
            // The same voice with a change elsewhere. It isn't the app's to undo or compare away.
            var changes = Current.ChangesTo(Original);
            Current = _answer;
            if (changes != null)
            {
                Original = _answer.Copy();
                foreach (var c in changes) Original.Set(Device, c.Element, c.Filter, c.Number, c.Value);
            }
            VoiceChanged?.Invoke();
        }
    }
}
