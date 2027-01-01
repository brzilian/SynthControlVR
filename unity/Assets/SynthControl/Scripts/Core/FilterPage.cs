using System;
using System.Collections.Generic;

namespace SynthControl.Core
{
    /// <summary>A button on the panel. Places and sizes are as in the mockup: 2 to the millimeter, from the top left.</summary>
    public sealed class PageButton
    {
        public string Text;
        public float X, Y, W, H;
        public Action Do;
        public Func<bool> IsOn = () => false, IsUsable = () => true;
        /// <summary>0 is the app's own color, 1 and 2 are the filters'.</summary>
        public int Tint;
        public double LitUntil = -1;
        public bool Has(float x, float y) => x >= X && x <= X + W && y >= Y && y <= Y + H;
    }

    /// <summary>
    /// The filter section, layout C: the sound's curve with a dot for each filter, and the envelope of the
    /// chosen one. Everything but the drawing is here, so that tools/core-check can use it with made-up
    /// fingers. Drag a dot sideways for cutoff or up and down for resonance: the first direction holds
    /// until you let go.
    /// </summary>
    public sealed partial class FilterPage
    {
        public const float Width = 1200, Height = 640, Meter = 1f / 2000f; // one unit in meters
        public const int Filters = 2, Points = 7, Fingers = 4;

        // The two graphs.
        public const float GraphTop = 148, GraphHeight = 378, GraphWidth = 570, LeftGraph = 20, RightGraph = 610;
        const float CurveLeft = LeftGraph + 34, CurveWide = 500, ZeroDb = GraphTop + 206, PerDb = 4.2f, Ceiling = GraphTop + 52;
        public const float Floor = GraphTop + 346, Middle = GraphTop + 206;
        const float PerLevel = 2.1f, FirstPoint = RightGraph + 32, HoldWide = 40, Narrowest = 44, Widest = (GraphWidth - 64 - HoldWide) / 6;
        /// <summary>A finger's way for the whole range of an envelope speed. The point itself moves less.</summary>
        const float SpeedWay = 160;
        /// <summary>A finger this far behind the panel is busy with something else.</summary>
        const float Behind = 0.04f;
        public const float DotRadius = 19, DotReach = 30, PointRadius = 10, PointReach = 22;
        static readonly string[] PointNames = { "Start", "Level 1", "Level 2", "Level 3", "Hold level", "Release 1", "Release 2" };

        readonly Sy55Session _synth;
        readonly Finger[] _fingers = new Finger[Fingers];
        readonly List<PageButton> _buttons = new List<PageButton>();
        int _element, _filter, _point = 1;

        sealed class Finger
        {
            public readonly SliderDrag Across = new SliderDrag(), Along = new SliderDrag();
            public readonly PressTracker Press = new PressTracker();
            public object Over;           // a PageButton, or a Handle
            public bool Held, Pinched;
            public float MovedX, MovedY;
            public int StartX, StartY;    // the values at the start of the drag
            public int Lock;              // 0 not decided, 1 sideways, 2 up and down
            public string Before;
        }

        /// <summary>A filter's dot, or a point of the envelope.</summary>
        public readonly struct Handle : IEquatable<Handle>
        {
            public readonly bool IsDot;
            public readonly int Index;
            public Handle(bool isDot, int index) { IsDot = isDot; Index = index; }
            public bool Equals(Handle o) => IsDot == o.IsDot && Index == o.Index;
            public override bool Equals(object o) => o is Handle h && Equals(h);
            public override int GetHashCode() => Index * 2 + (IsDot ? 1 : 0);
        }

        public FilterPage(Sy55Session synth, Action save, Action setup)
        {
            _synth = synth;
            for (int i = 0; i < Fingers; i++) _fingers[i] = new Finger();
            _synth.VoiceChanged += () => { Settle(); Dirty = true; };

            Add("Read", 540, 20, 112, 44, _synth.Read, usable: () => Connected && _synth.Device >= 0 && !_synth.Busy);
            Add("Setup", 672, 20, 112, 44, setup);
            Add("Undo", 804, 20, 112, 44, _synth.Undo, usable: () => Connected && _synth.CanUndo);
            Add("Compare", 936, 20, 112, 44, _synth.Compare, () => _synth.Comparing, () => Connected && (_synth.Comparing || _synth.IsEdited));
            Add("Save", 1068, 20, 112, 44, save, usable: () => _synth.Current != null && !_synth.Comparing);
            const float wide = 124.75f, step = 144.75f;
            for (int i = 0; i < 4; i++)
            {
                int e = i;
                Add("Element " + (i + 1), 20 + i * step, 84, wide, 44, () => { _element = e; Settle(); }, () => _element == e, () => e < Elements);
            }
            Add("Filter", 621, 84, wide, 44, () => { }, () => true);
            foreach (var (name, i) in new[] { ("Amp", 1), ("LFO", 2), ("Effect", 3) }) Add(name, 621 + i * step, 84, wide, 44, () => { }, usable: () => false);

            for (int f = 0; f < Filters; f++)
                for (int k = 0; k < (f == 0 ? 3 : 2); k++)
                {
                    int filter = f, type = k;
                    Add(new[] { "THRU", "LPF", "HPF" }[k], (f == 0 ? 20 : 328) + k * 96, 572, 76, 44, () => ChooseType(filter, type), () => TypeOf(filter) == type, () => Editable, f + 1);
                }
            foreach (var (name, mode, i) in new[] { ("EG", Sy55Voice.ByEg, 0), ("EG+V", Sy55Voice.ByEgAndVelocity, 1), ("LFO", Sy55Voice.ByLfo, 2) })
                Add(name, 610 + i * 84, 572, 64, 44, () => Step(Chosen, Sy55Voice.Mode, mode), () => AnyOn && Value(Chosen, Sy55Voice.Mode) == mode, () => Editable && AnyOn);
            AddStepper(864, Sy55Voice.Velocity);
            AddStepper(1032, Sy55Voice.ModAmount);
        }

        void Add(string text, float x, float y, float w, float h, Action act, Func<bool> on = null, Func<bool> usable = null, int tint = 0)
        {
            var b = new PageButton { Text = text, X = x, Y = y, W = w, H = h, Do = act, Tint = tint };
            if (on != null) b.IsOn = on;
            if (usable != null) b.IsUsable = usable;
            _buttons.Add(b);
        }

        void AddStepper(float x, int number)
        {
            foreach (int by in new[] { -1, 1 })
                Add(by < 0 ? "\u2212" : "+", by < 0 ? x : x + 100, 570, 48, 48, () =>
                    Step(0, number, Sy55Voice.Raw(Math.Max(-7, Math.Min(7, Sy55Voice.Signed(Value(0, number)) + by)))), usable: () => Editable);
        }

        // ---- what to draw

        /// <summary>Something changed that is drawn. Whoever draws it sets this back.</summary>
        public bool Dirty { get; set; } = true;
        /// <summary>What a drag did, for the log.</summary>
        public event Action<string> Note;

        public IReadOnlyList<PageButton> Buttons => _buttons;
        public bool HasVoice => _synth.Heard != null && _synth.Heard.Elements > 0;
        public bool IsDrumVoice => _synth.Heard != null && _synth.Heard.Elements == 0;
        /// <summary>Messages reach the synth. Without that nothing can be changed.</summary>
        public bool Connected { get => _connected; set { if (_connected != value) { _connected = value; Dirty = true; } } }
        bool _connected = true;
        bool Editable => HasVoice && Connected && _synth.CanEdit;
        int Elements => _synth.Heard == null ? 0 : _synth.Heard.Elements;
        public int Element => _element;
        public int ChosenPoint => _point;
        int Value(int filter, int number) => HasVoice ? _synth.Heard.Get(_element, filter, number) : 0;
        int TypeOf(int filter) => HasVoice ? Value(filter, Sy55Voice.Type) : -1;
        public bool IsOn(int filter) => TypeOf(filter) > Sy55Voice.Thru;
        public bool AnyOn => IsOn(0) || IsOn(1);
        /// <summary>The filter whose envelope shows. One that is off has nothing to show.</summary>
        public int Chosen => IsOn(_filter) || !IsOn(1 - _filter) ? _filter : 1 - _filter;
        public int Cutoff(int filter) => Value(filter, Sy55Voice.CutoffNumber);
        public int Resonance => Value(0, Sy55Voice.Resonance);
        /// <summary>Resonance only does something in a low-pass filter.</summary>
        public bool HasResonance => TypeOf(0) == Sy55Voice.LowPass || TypeOf(1) == Sy55Voice.LowPass;
        public bool MovedByLfo => AnyOn && Value(Chosen, Sy55Voice.Mode) == Sy55Voice.ByLfo;
        public bool HasEnvelope => AnyOn && !MovedByLfo;
        public string Velocity => WithSign(Sy55Voice.Signed(Value(0, Sy55Voice.Velocity)));
        public string ModAmount => WithSign(Sy55Voice.Signed(Value(0, Sy55Voice.ModAmount)));
        static string WithSign(int v) => v > 0 ? "+" + v : v.ToString();

        int Level(int point) => Value(Chosen, Sy55Voice.Level0 + point) - 64;
        int Speed(int point) => Value(Chosen, Sy55Voice.Rate1 + point - 1);
        public string PointText => PointNames[_point] + ": " + WithSign(Level(_point)) + (_point == 0 ? "" : ", speed " + Speed(_point));

        static float CurveX(float cutoff) => CurveLeft + cutoff * CurveWide / 127f;
        static float DbY(double db) => Math.Max(Ceiling, ZeroDb - (float)db * PerDb);
        double PeakDb => -6 + Resonance * 30.0 / 99;

        // Measured on the SY55 for SYMPC: 9.34 octaves over the cutoff's range, 12 dB an octave.
        double Gain(int filter, float cutoff)
        {
            int type = TypeOf(filter);
            if (type <= Sy55Voice.Thru) return 0;
            double r = Math.Pow(2, 9.34 * (cutoff - Cutoff(filter)) / 127), q = Math.Pow(10, (type == Sy55Voice.LowPass ? PeakDb : -6) / 20);
            double g = 1 / Math.Sqrt((1 - r * r) * (1 - r * r) + r / q * (r / q));
            return 20 * Math.Log10(Math.Max(1e-5, type == Sy55Voice.HighPass ? g * r * r : g));
        }

        /// <summary>Both filters together, ending where the curve meets the floor.</summary>
        public void Curve(List<(float X, float Y)> into)
        {
            into.Clear();
            for (float c = 0; c <= 127f; c += 0.5f)
            {
                float y = DbY(Gain(0, c) + Gain(1, c));
                if (y < Floor) into.Add((CurveX(c), y));
            }
        }

        public (float X, float Y) Dot(int filter) => (CurveX(Cutoff(filter)), DbY(TypeOf(filter) == Sy55Voice.LowPass ? PeakDb : -6));

        public (float X, float Y) Point(int i)
        {
            float x = FirstPoint;
            for (int k = 1; k <= i; k++)
            {
                if (k == 5) x += HoldWide;
                x += Narrowest + (1 - Speed(k) / 63f) * (Widest - Narrowest);
            }
            return (x, Middle - Level(i) * PerLevel);
        }

        /// <summary>Where the key is let go.</summary>
        public float ReleaseX => Point(4).X + HoldWide;

        // ---- fingers

        /// <summary>
        /// One frame of a pointing ray, from any distance. A pinch counts as a finger that is well in. Opening
        /// the fingers moves the ray, so letting go takes back the last moment, as when a hand drops through.
        /// </summary>
        public void Aim(int finger, double now, float x, float y, bool pinched)
        {
            var f = _fingers[finger];
            bool letGo = f.Pinched && !pinched;
            f.Pinched = pinched;
            Touch(finger, now, x, y, pinched ? -0.010f : letGo && f.Held ? -0.06f : 0.02f, AimReach);
        }

        /// <summary>A ray is less steady than a fingertip, so it may miss by more.</summary>
        const float AimReach = 1.5f;

        /// <summary>One frame of one finger, or of a ray, which counts as far in while it is held.</summary>
        /// <param name="height">In front of the panel, in meters. Negative is behind it.</param>
        public void Touch(int finger, double now, float x, float y, float height, float reach = 1)
        {
            var f = _fingers[finger];
            float t = (float)now;
            if (!f.Held)
            {
                object over = height < SliderDrag.HoverHeight && height > -Behind ? Find(x, y, reach) : null;
                if (over is Handle h && TakenByOther(finger, h)) over = null;
                if (!Equals(over, f.Over))
                {
                    f.Over = over;
                    Dirty = true;
                    f.Across.Cancel();
                    f.Along.Cancel();
                    f.Press.Step(0, false);
                }
                if (over is PageButton b)
                {
                    if (f.Press.Step(height, true) && b.IsUsable()) { b.LitUntil = _litUntil = now + 0.15; b.Do(); Dirty = true; }
                    return;
                }
            }
            if (!(f.Over is Handle handle)) return;
            float dx = f.Across.Step(t, height, true, x * Meter) / Meter, dy = f.Along.Step(t, height, true, y * Meter) / Meter;
            if (!f.Held && f.Across.State == SliderDrag.Phase.Held) Begin(f, handle);
            if (!f.Held) return;
            Move(f, handle, dx, dy);
            if (f.Across.State != SliderDrag.Phase.Held) End(f, handle);
        }

        public void Lost(int finger, double now)
        {
            var f = _fingers[finger];
            f.Pinched = false;
            f.Across.Lost((float)now);
            f.Along.Lost((float)now);
            f.Press.Step(0, false);
            if (f.Held && f.Across.State == SliderDrag.Phase.Held) return;
            if (f.Held && f.Over is Handle h) End(f, h);
            if (f.Over != null) Dirty = true;
            f.Over = null;
        }

        /// <summary>Lets go of everything, as when the panel closes.</summary>
        public void LetGo()
        {
            foreach (var f in _fingers)
            {
                f.Across.Cancel();
                f.Along.Cancel();
                f.Press.Step(0, false);
                if (f.Held && f.Over is Handle h) End(f, h);
                f.Over = null;
            }
        }

        public bool IsHeld(Handle h) => Any(h, true);
        public bool IsHovered(Handle h) => Any(h, false);
        public bool IsHovered(PageButton b) { foreach (var f in _fingers) if (ReferenceEquals(f.Over, b)) return true; return false; }

        bool Any(Handle h, bool held)
        {
            foreach (var f in _fingers) if (f.Over is Handle o && o.Equals(h) && (f.Held || !held)) return true;
            return false;
        }

        bool TakenByOther(int finger, Handle h)
        {
            for (int i = 0; i < Fingers; i++) if (i != finger && _fingers[i].Held && _fingers[i].Over is Handle o && o.Equals(h)) return true;
            return false;
        }

        object Find(float x, float y, float wider)
        {
            foreach (var b in _buttons) if (b.Has(x, y)) return b;
            if (!Editable) return null;
            object best = null;
            float nearest = 1; // as a share of its reach
            void Try(Handle h, (float X, float Y) at, float reach)
            {
                float d = (float)Math.Sqrt((x - at.X) * (x - at.X) + (y - at.Y) * (y - at.Y)) / (reach * wider);
                if (d > nearest) return;
                nearest = d;
                best = h;
            }
            for (int i = 0; i < Filters; i++) if (IsOn(i)) Try(new Handle(true, i), Dot(i), DotReach);
            if (HasEnvelope) for (int i = 0; i < Points; i++) Try(new Handle(false, i), Point(i), PointReach);
            return best;
        }

        void Begin(Finger f, Handle h)
        {
            f.Held = true;
            f.MovedX = f.MovedY = 0;
            f.Lock = 0;
            _synth.Touched = true;
            _synth.StartStep();
            if (h.IsDot)
            {
                _filter = h.Index;
                f.StartX = Cutoff(h.Index);
                f.StartY = Resonance;
            }
            else
            {
                _point = h.Index;
                f.StartX = h.Index == 0 ? 0 : Speed(h.Index);
                f.StartY = Level(h.Index);
            }
            f.Before = Describe(h);
            Dirty = true;
        }

        void Move(Finger f, Handle h, float dx, float dy)
        {
            if (dx == 0 && dy == 0) return;
            if (h.IsDot)
            {
                if (f.Lock == 0) f.Lock = Math.Abs(dx) >= Math.Abs(dy) ? 1 : 2;
                if (f.Lock == 1)
                {
                    f.MovedX += dx;
                    _synth.Change(_element, h.Index, Sy55Voice.CutoffNumber, Round(f.StartX + f.MovedX * 127f / CurveWide));
                }
                else if (TypeOf(h.Index) == Sy55Voice.LowPass)
                {
                    f.MovedY += dy;
                    _synth.Change(_element, 0, Sy55Voice.Resonance, Round(f.StartY - f.MovedY * 99f / (30 * PerDb)));
                }
            }
            else
            {
                f.MovedX += dx;
                f.MovedY += dy;
                _synth.Change(_element, Chosen, Sy55Voice.Level0 + h.Index, Round(f.StartY - f.MovedY / PerLevel) + 64);
                if (h.Index > 0) _synth.Change(_element, Chosen, Sy55Voice.Rate1 + h.Index - 1, Round(f.StartX - f.MovedX * 63f / SpeedWay));
            }
            Dirty = true;
        }

        void End(Finger f, Handle h)
        {
            f.Held = false;
            bool any = false;
            foreach (var other in _fingers) any |= other.Held;
            _synth.Touched = any;
            string now = Describe(h);
            if (now != f.Before) Note?.Invoke(f.Before + " -> " + now);
            Dirty = true;
        }

        string Describe(Handle h) => "E" + (_element + 1) + " " + (h.IsDot ? "filter " + (h.Index + 1) + " cutoff " + Cutoff(h.Index) + " resonance " + Resonance
            : "filter " + (Chosen + 1) + " " + PointNames[h.Index] + " " + Level(h.Index) + (h.Index == 0 ? "" : " speed " + Speed(h.Index)));

        static int Round(float v) => (int)Math.Round(v);

        // ---- the buttons

        void ChooseType(int filter, int type)
        {
            _synth.StartStep();
            _synth.Change(_element, filter, Sy55Voice.Type, type);
            // The highest cutoff is lower for HPF.
            if (Cutoff(filter) > _synth.Current.Highest(_element, filter, Sy55Voice.CutoffNumber)) _synth.Change(_element, filter, Sy55Voice.CutoffNumber, 127);
            _filter = filter;
            Note?.Invoke("E" + (_element + 1) + " filter " + (filter + 1) + " type " + type);
        }

        void Step(int filter, int number, int value)
        {
            _synth.StartStep();
            _synth.Change(_element, filter, number, value);
            Note?.Invoke("E" + (_element + 1) + " filter " + (filter + 1) + " number " + number.ToString("X2") + " = " + value);
        }

        void Settle()
        {
            if (_element >= Math.Max(1, Elements)) _element = 0;
        }
    }
}
