using System.Collections.Generic;

namespace SynthControl.Core
{
    // How the filter section looks. Colors are LiveVR's.
    public sealed partial class FilterPage
    {
        const int Glass = 0x17181C, Edge = 0x9EA6B3, Pad = 0x0D0E10, Ink = 0xEBF0F2, Soft = 0xC2C9D1, Dim = 0xA7AEB9, Outline = 0x5C616B, Body = 0x33363D,
            Cyan = 0x8FE3E8, Dark = 0x101114, Grid = 0x3B3F47, Good = 0x7FE0A0, Warn = 0xFFCF70, OffInk = 0x7C828D, White = 0xFFFFFF;
        static readonly int[] Tints = { Cyan, 0xFFA94D, 0xA9B4FF };

        readonly List<(float X, float Y)> _line = new List<(float X, float Y)>();
        string _message;
        double _messageUntil, _litUntil = -1;

        /// <summary>How the connection is doing, and what to do about it if there is no voice to show.</summary>
        public string Status { get => _status; set { if (_status != value) { _status = value; Dirty = true; } } }
        public string Hint { get => _hint; set { if (_hint != value) { _hint = value; Dirty = true; } } }
        string _status = "", _hint = "";

        /// <summary>Shows a message at the top for a few seconds.</summary>
        public void Say(string message, double now)
        {
            _message = message;
            _messageUntil = now + 5;
            Dirty = true;
        }

        /// <summary>Call every frame, for what ends by itself.</summary>
        public void Tick(double now)
        {
            if (_message != null && now > _messageUntil) { _message = null; Dirty = true; }
            if (_litUntil >= 0 && now > _litUntil) { _litUntil = -1; Dirty = true; }
        }

        static int Mix(int a, int b, float share)
        {
            int One(int shift) => (int)((a >> shift & 255) * (1 - share) + (b >> shift & 255) * share + 0.5f) << shift;
            return One(16) | One(8) | One(0);
        }

        public void Draw(Drawing d, double now)
        {
            d.Clear();
            d.Box(Edge, 0, -1.5f, -1.5f, Width + 3, Height + 3, 15.5f);
            d.Box(Glass, 1, 0, 0, Width, Height, 14);

            string name = _synth.Heard == null ? "No voice yet" : _synth.Heard.Name;
            d.Write(name, 20, 42, 26, Ink, bold: true, w: 200);
            bool fine = Connected && _synth.Answers && !_synth.Comparing && _message == null;
            d.Disc(fine ? 0x5CD17A : Warn, 2, 233, 42, 5);
            d.Write(_message ?? (_synth.Comparing ? "Playing the voice as it was read" : _status), 246, 42, 16, fine ? Good : Warn, w: 280);
            foreach (var b in _buttons) DrawButton(d, b, now);
            d.Box(Outline, 2, 599, 84, 2, 44);

            d.Box(Pad, 2, LeftGraph, GraphTop, GraphWidth, GraphHeight, 10);
            d.Box(Pad, 2, RightGraph, GraphTop, GraphWidth, GraphHeight, 10);
            if (HasVoice) { DrawCurve(d); DrawEnvelope(d); }
            else d.Write(IsDrumVoice ? "This is a drum voice. It has no filters. Choose another voice on the SY55." : _hint, LeftGraph + GraphWidth / 2, Middle, 20, Ink, 0, w: 420);

            d.Write("Filter 1", 20, 556, 16, Tints[1], bold: true);
            d.Write("Filter 2", 328, 556, 16, Tints[2], bold: true);
            d.Write("Moved by", 610, 556, 16, Soft);
            d.Write("Velocity", 864, 556, 16, Soft);
            d.Write("Mod amount", 1032, 556, 16, Soft);
            d.Write(HasVoice ? Velocity : "", 938, 594, 22, Ink, 0, true, 52);
            d.Write(HasVoice ? ModAmount : "", 1106, 594, 22, Ink, 0, true, 52);
        }

        void DrawButton(Drawing d, PageButton b, double now)
        {
            bool usable = b.IsUsable(), on = (b.Tint == 0 || HasVoice) && b.IsOn(), lit = now < b.LitUntil, hover = usable && IsHovered(b);
            int tint = Tints[b.Tint], fill = on || lit ? tint : !usable ? Mix(Glass, Body, 0.35f) : hover ? Mix(Body, Cyan, 0.3f) : Body;
            d.Box(hover ? White : on || lit ? tint : usable ? Outline : Mix(Glass, Outline, 0.4f), 2, b.X, b.Y, b.W, b.H, 8);
            d.Box(fill, 3, b.X + 1.5f, b.Y + 1.5f, b.W - 3, b.H - 3, 6.5f);
            int ink = on || lit ? Dark : usable ? Ink : OffInk;
            float x = b.X + b.W / 2, y = b.Y + b.H / 2;
            if (b.Text != "+" && b.Text != "\u2212") { d.Write(b.Text, x, y, 16, ink, 0, true, b.W); return; }
            d.Box(ink, 4, x - 8, y - 1.5f, 16, 3); // the font may lack a minus sign
            if (b.Text == "+") d.Box(ink, 4, x - 1.5f, y - 8, 3, 16);
        }

        void DrawCurve(Drawing d)
        {
            d.Box(Grid, 3, LeftGraph + 20, ZeroDb - 0.75f, GraphWidth - 40, 1.5f);
            d.Write("low", LeftGraph + 20, GraphTop + 362, 15, Dim);
            d.Write("high", LeftGraph + GraphWidth - 20, GraphTop + 362, 15, Dim, 1);
            Curve(_line);
            d.Fill(Mix(Pad, Ink, 0.10f), 3, _line, Floor);
            d.Path(Ink, 5, _line, 4);
            float x = LeftGraph + 20;
            for (int i = 0; i < Filters; i++)
            {
                if (!IsOn(i)) continue;
                int color = Tints[i + 1];
                var h = new Handle(true, i);
                var (dx, dy) = Dot(i);
                bool chosen = Chosen == i;
                int top = chosen ? 8 : 6;
                d.Dashes(color, 4, dx, dy, dx, Floor, 2, 5);
                float r = DotRadius + (IsHeld(h) ? 4 : 0);
                d.Disc(chosen || IsHovered(h) ? White : Pad, top, dx, dy, r + 2);
                d.Disc(color, top + 1, dx, dy, r - 2);
                var other = Dot(1 - i);
                bool hidden = !chosen && IsOn(1 - i) && (other.X - dx) * (other.X - dx) + (other.Y - dy) * (other.Y - dy) < 30 * 30;
                if (!hidden) d.Write((i + 1).ToString(), dx, dy, 18, Dark, 0, true, 40);
                string label = IsOn(1 - i) ? "Cutoff " + (i + 1) : "Cutoff";
                d.Write(label, x, GraphTop + 26, 16, Soft);
                d.Write(Cutoff(i).ToString(), x + (IsOn(1 - i) ? 70 : 56), GraphTop + 25, 20, color, bold: true);
                x += 142;
            }
            if (!HasResonance) return;
            d.Write("Resonance", x, GraphTop + 26, 16, Soft);
            d.Write(Resonance.ToString(), x + 90, GraphTop + 25, 20, Ink, bold: true);
        }

        void DrawEnvelope(Drawing d)
        {
            int color = AnyOn ? Tints[Chosen + 1] : Dim;
            d.Write(AnyOn ? "Filter " + (Chosen + 1) + " envelope" : "Envelope", RightGraph + 20, GraphTop + 26, 16, color, bold: true);
            if (!HasEnvelope)
            {
                d.Write(AnyOn ? "The LFO moves this filter, so its envelope has no effect." : "Both filters are off. Choose LPF or HPF below to turn one on.", RightGraph + GraphWidth / 2, Middle, 20, Ink, 0, w: 388);
                return;
            }
            d.Write(PointText, RightGraph + GraphWidth - 20, GraphTop + 26, 16, Soft, 1);
            d.Dashes(Outline, 3, RightGraph + 20, Middle, RightGraph + GraphWidth - 20, Middle, 1.5f, 6);
            d.Write("Cutoff " + Cutoff(Chosen), RightGraph + GraphWidth - 22, Middle - 13, 15, Dim, 1);
            d.Box(Outline, 3, ReleaseX - 0.75f, GraphTop + 56, 1.5f, 292);
            d.Write("key released", ReleaseX, GraphTop + 362, 15, Dim, 0);
            d.Write("key pressed", RightGraph + 20, GraphTop + 362, 15, Dim);
            _line.Clear();
            for (int i = 0; i < Points; i++)
            {
                _line.Add(Point(i));
                if (i == 4) _line.Add((ReleaseX, Point(4).Y));
            }
            d.Fill(Mix(Pad, color, 0.14f), 2, _line, Middle);
            d.Path(color, 5, _line, 4);
            for (int i = 0; i < Points; i++)
            {
                var h = new Handle(false, i);
                var (x, y) = Point(i);
                bool chosen = i == _point;
                float r = (chosen ? 13 : PointRadius) + (IsHeld(h) ? 3 : 0);
                d.Disc(IsHovered(h) && !chosen ? White : color, 6, x, y, r + 2);
                d.Disc(chosen ? White : Pad, 7, x, y, r - 2);
            }
        }
    }
}
