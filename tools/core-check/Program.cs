using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SynthControl.Core;
using V = System.Numerics.Vector3;

// A stand-in SY55, written from the MIDI Data Format and not from the app's own code, so that a
// mistake in one doesn't hide in the other. Bytes take their real time on a 31,250 baud cable.
class FakeSy55
{
    public byte[] Data; public int Device = 0; public bool AnswersEditBuffer = true, TakesVoices = true;
    public int DamageEvery, DropEvery, Changes, Voices, Deaf, Asked; int _dumps; // Deaf: so many requests get lost first
    public byte At(int e, int off) => Data[37 + 9 * (Data[0] == 5 ? 1 : Data[0] == 6 ? 2 : 4) + 112 * e + off];
    // Turned on the synth itself.
    public byte[] Turn(int e, int f, int n2, byte v) { var m = new byte[] { 0xF0, 0x43, (byte)(0x10 | Device), 0x35, 9, (byte)(f << 6 | e << 4), 0, (byte)n2, 0, v, 0xF7 }; Get(m, 0); return m; }
    public readonly List<(double at, byte[] piece)> Out = new();
    double _cableFree;
    public static byte[] Make(int elements, string name)
    {
        int size = elements == 1 ? 158 : elements == 2 ? 279 : elements == 4 ? 521 : 586;
        var d = new byte[size]; var r = new Random(7);
        for (int i = 0; i < size; i++) d[i] = (byte)r.Next(1, 128);
        d[0] = (byte)(elements == 1 ? 5 : elements == 2 ? 6 : elements == 4 ? 7 : 10);
        Encoding.ASCII.GetBytes(name.PadRight(10)).CopyTo(d, 1);
        return d;
    }
    public void Get(byte[] m, double now)
    {
        double at = Math.Max(now, _cableFree) + m.Length * 0.00032; _cableFree = at;
        if (m[0] != 0xF0 || m[^1] != 0xF7 || m[1] != 0x43 || (m[2] & 15) != Device) return;
        if ((m[2] >> 4) == 2 && m.Length == 31) { Asked++; if (Deaf > 0) { Deaf--; return; } if (m[28] == 0x7F ? AnswersEditBuffer : m[28] == 0) Dump(at, m[28]); }
        Changes += (m[2] >> 4) == 1 ? 1 : 0;
        if ((m[2] >> 4) == 1 && m[3] == 0x35 && m[4] == 9)
        {
            int f = (m[5] >> 6) & 1, e = (m[5] >> 4) & 3, n = Data[0] == 5 ? 1 : Data[0] == 6 ? 2 : 4;
            Data[37 + 9 * n + 112 * e + (m[7] >= 0x32 ? 85 + m[7] - 0x32 : (f == 0 ? 27 : 56) + m[7])] = m[9];
        }
        else if (TakesVoices && (m[2] >> 4) == 0 && m[3] == 0x7A && m[30] == 0x7F && m[4..].Skip(2).SkipLast(1).Sum(b => b) % 128 == 0) { Data = m[32..^2]; Voices++; }
    }
    void Dump(double at, byte memory)
    {
        _dumps++;
        if (DropEvery > 0 && _dumps % DropEvery == 0) return;
        var body = Encoding.ASCII.GetBytes("LM  8103VC").Concat(new byte[14]).Concat(new[] { memory, (byte)0 }).Concat(Data).ToArray();
        var m = new byte[] { 0xF0, 0x43, (byte)Device, 0x7A, (byte)(body.Length / 128), (byte)(body.Length % 128) }.Concat(body)
            .Append((byte)((128 - body.Sum(b => b) % 128) % 128)).Append((byte)0xF7).ToArray();
        if (DamageEvery > 0 && _dumps % DamageEvery == 0) m[100] ^= 1;
        for (int i = 0; i < m.Length; i += 20) // pieces, with active sensing between them
            Out.Add((at + Math.Min(i + 20, m.Length) * 0.00032, m[i..Math.Min(i + 20, m.Length)].Append((byte)0xFE).ToArray()));
    }
}

static class Program
{
    static int _failed;
    static void Places()
    {
        bool Close(V a, V b, float by = 0.0001f) => V.Distance(a, b) < by;
        // The player looks along +Z. Unity's axes: X right, Y up, Z ahead.
        var s = SynthPlace.FromCorners(new V(-0.45f, 0.8f, 0.4f), new V(0.45f, 0.8f, 0.4f));
        Check("place: right, up and back are where they should be", Close(s.Point(V.UnitX), new V(1, 0.8f, 0.4f)) && Close(s.Point(V.UnitY), new V(0, 1.8f, 0.4f)) && Close(s.Point(V.UnitZ), new V(0, 0.8f, 1.4f)));
        var turned = SynthPlace.FromCorners(new V(1, 0.8f, 0.45f), new V(1, 0.82f, -0.45f)); // facing +X, right end higher
        Check("place: turned a quarter and leaning", turned.Point(V.UnitZ).X > 1.99f && turned.Point(V.UnitX * 0.45f).Z < -0.44f && turned.Point(V.UnitX * 0.45f).Y > 0.815f && turned.Point(V.UnitY).Y > 1.7f);
        var marker = new RigidPose(new V(0.3f, 0.85f, 0.6f), System.Numerics.Quaternion.CreateFromYawPitchRoll(0.4f, -1.5f, 0.2f));
        var kept = turned.From(marker);
        var moved = new RigidPose(new V(-2, 1, 3), System.Numerics.Quaternion.CreateFromYawPitchRoll(2, 0.1f, 0));
        var again = moved.Then(marker).Then(kept);
        Check("place: found again from the marker after everything moved", Close(again.Point(new V(0.4f, 0, 0.3f)), moved.Then(turned).Point(new V(0.4f, 0, 0.3f))) && RigidPose.Angle(again, moved.Then(turned)) < 0.1f);
        Check("place: marker from synth undoes synth from marker", Close(turned.Then(kept.Inverse()).At, marker.At));
        var slipped = new RigidPose(turned.At + new V(0.01f, -0.004f, 0.006f), turned.Turn);
        var put = SynthPlace.Corrected(slipped, kept, marker);
        Check("place: a slipped synth goes back to its marker", Close(put.At, turned.At) && RigidPose.Angle(put, turned) < 0.1f);
        var seen = new MarkerSightings(); bool done = false; int calls = 0;
        for (; !done; calls++) done = seen.Add(calls / 72.0, new RigidPose(marker.At + new V((calls / 10 % 2 * 2 - 1) * 0.002f, 0, 0), calls / 10 % 2 == 0 ? marker.Turn : -marker.Turn));
        var mean = seen.Average();
        Check("marker: averages separate sightings, not frames", seen.Count == 5 && calls > 40 && Close(mean.At, marker.At, 0.001f) && RigidPose.Angle(mean, marker) < 0.1f && seen.Spread < 0.003f);
        seen = new MarkerSightings(); Check("marker: one sighting is enough if it never changes", !seen.Add(0, marker) && !seen.Add(2.9, marker) && seen.Add(3.1, marker) && seen.Count == 1);
        seen = new MarkerSightings(); done = false; var off = new RigidPose(marker.At + new V(0.4f, 0.3f, -0.3f), marker.Turn); int n = 0;
        while (!done) { var p = n < 2 ? off : marker; done = seen.Add(n * 0.1, new RigidPose(p.At + V.UnitX * n * 0.0002f, p.Turn)); n++; }
        Check("marker: first sightings half a meter off are ignored", n == 7 && seen.Count == 5 && seen.Ignored == 2 && Close(seen.Average().At, marker.At, 0.002f) && seen.Spread < 0.001f);
        // January 1, 11:51: what the Quest reported when the app believed that the SY55 had moved half a meter.
        var real = new[] { new V(-.1821f, .5147f, .7194f), new V(-.1778f, .5148f, .7211f), new V(-.1341f, .5199f, .7165f), new V(-.0693f, .9314f, .4652f), new V(-.0696f, .9309f, .4657f),
            new V(-.0698f, .9305f, .4663f), new V(-.1358f, .5205f, .7194f), new V(-.1818f, .5143f, .7253f), new V(-.1817f, .5143f, .7253f), new V(-.1818f, .5144f, .7253f) };
        var turnless = System.Numerics.Quaternion.Identity; var home = new RigidPose(new V(-.0700f, .9310f, .4650f), turnless);
        seen = new MarkerSightings(); done = false; for (int i = 0; i < real.Length && !done; i++) done = seen.Add(i * 0.3, new RigidPose(real[i], turnless), home);
        if (!done) done = seen.Add(6, new RigidPose(real[9], turnless), home);
        Check("marker: the false move of January 1 is not believed", done && Close(seen.Average().At, home.At, 0.002f));
        seen = new MarkerSightings(); int late = 0; while (!seen.Add(late * 0.2, new RigidPose(real[0] + V.UnitX * late * 0.0001f, turnless), home)) late++;
        Check("marker: a real move is believed, after longer", late == 19 && seen.Average().At.Y < 0.6f);
        seen = new MarkerSightings(); int back = 0; // the anchor settles after the second sighting
        while (!seen.Add(back * 0.2, new RigidPose(home.At + V.UnitX * back * 0.0001f, turnless), back < 2 ? new RigidPose(V.Zero, turnless) : home)) back++;
        Check("marker: quick again after a headset break", back == 4);
        Check("marker: wrong size or a leaning synth is doubted", SynthPlace.Doubt(marker, 0.11f, null) != null && SynthPlace.Doubt(marker, 0.058f, marker.Inverse()) == null && SynthPlace.Doubt(marker, 0.058f, kept) == null
            && SynthPlace.Doubt(new RigidPose(marker.At, System.Numerics.Quaternion.CreateFromYawPitchRoll(0, 0.3f, 0) * marker.Turn), 0.058f, kept) != null);
        var d = new DriftLog(); for (int i = 0; i < 9; i++) d.Add(0.004f);
        Check("drift: nine checks aren't enough", d.Summary.StartsWith("NOT YET")); d.Add(0.0095f); Check("drift: " + d.Summary, d.Summary.StartsWith("PASS"));
        d.Add(0.011f); Check("drift: one over 1 cm fails", d.Summary.StartsWith("NOT YET"));
    }

    // Filters as a real voice would have them: 1 is LPF at 75, 2 is off.
    static byte[] Patch()
    {
        var d = FakeSy55.Make(4, "Get Lucky");
        for (int e = 0; e < 4; e++) { int at = 37 + 36 + 112 * e; for (int i = 27; i < 88; i++) d[at + i] = 0; d[at + 27] = 1; d[at + 28] = 75; d[at + 57] = 127; d[at + 85] = 40; d[at + 86] = 11;
            for (int f = 27; f <= 56; f += 29) for (int i = 0; i < 7; i++) { d[at + f + 9 + i] = 64; if (i < 6) d[at + f + 3 + i] = 30; } }
        return d;
    }

    static void Filters()
    {
        var synth = new FakeSy55 { Data = Patch() }; double now = 1; var log = new List<string>(); var notes = new List<string>(); int saved = 0;
        var s = new Sy55Session(m => synth.Get(m, now)); s.Log += log.Add; var page = new FilterPage(s, () => saved++, () => { }); page.Note += notes.Add;
        void Frame() { now += 1 / 72.0; foreach (var p in synth.Out.Where(p => p.at <= now).ToList()) { s.Receive(p.piece); synth.Out.Remove(p); } s.Tick(now); }
        void Wait(double t) { for (double end = now + t; now < end;) Frame(); }
        // A finger comes from the front, goes 9 mm in, moves, and comes out again.
        void Drag(int i, float x, float y, float dx, float dy, double seconds = 0.5, float curl = 0)
        {
            for (float h = 0.03f; h > -0.009f; h -= 0.002f) { page.Touch(i, now, x, y, h); Frame(); }
            int n = (int)(seconds * 72); for (int k = 1; k <= n; k++) { page.Touch(i, now, x + dx * k / n + curl * (float)Math.Sin(k * 0.3), y + dy * k / n + curl * (float)Math.Cos(k * 0.2), -0.009f); Frame(); }
            for (float h = -0.009f; h < 0.04f; h += 0.002f) { page.Touch(i, now, x + dx, y + dy, h); Frame(); }
            page.Lost(i, now); Wait(0.1);
        }
        void Push(string text, int which = 0) { var b = page.Buttons.Where(q => q.Text == text).ElementAt(which); Drag(0, b.X + b.W / 2, b.Y + b.H / 2, 0, 0, 0.1); }
        s.FindSynth(); Wait(1);
        Check("filter page: shows the voice", page.HasVoice && page.Cutoff(0) == 75 && page.IsOn(0) && !page.IsOn(1) && page.Resonance == 40 && page.Velocity == "-3");
        var before = (byte[])synth.Data.Clone(); var at = page.Dot(0);
        Drag(0, at.X, at.Y, 120, 30, 0.3, 1.5f);
        Check("dot: sideways moves the cutoff only, here and on the synth: " + notes.LastOrDefault(), page.Cutoff(0) > 87 && page.Cutoff(0) < 105 && page.Resonance == 40 && synth.At(0, 28) == page.Cutoff(0) && synth.At(1, 28) == 75);
        Check("dot: a drag sends no more than 30 a second", synth.Changes > 4 && synth.Changes < 20);
        int cut = page.Cutoff(0); at = page.Dot(0); Drag(0, at.X, at.Y, 20, -60, 0.3);
        Check("dot: upward raises resonance only", page.Cutoff(0) == cut && page.Resonance > 50 && synth.At(0, 85) == page.Resonance);
        Push("Undo"); Check("undo: one drag at a time", page.Resonance == 40 && synth.At(0, 85) == 40 && page.Cutoff(0) == cut);
        at = page.Dot(0); Drag(0, at.X, at.Y, 1, 1, 0.5, 1f); Check("dot: a touch without a move changes nothing", page.Cutoff(0) == cut && page.Resonance == 40);
        for (float y = at.Y - 200; y < at.Y + 200; y += 8) { page.Touch(0, now, at.X, y, -0.02f); Frame(); } page.Lost(0, now); Wait(0.3);
        Check("dot: a hand passing through changes nothing", page.Cutoff(0) == cut && page.Resonance == 40);
        Push("Compare"); Check("compare: the old sound, without a whole voice", s.Comparing && synth.Data.SequenceEqual(before) && synth.Voices == 0);
        at = page.Dot(0); Drag(0, at.X, at.Y, 100, 0); Check("compare: nothing can be changed meanwhile", synth.Data.SequenceEqual(before));
        Push("Compare"); Check("compare: and back to the edit", !s.Comparing && synth.At(0, 28) == cut && page.Cutoff(0) == cut);
        var p1 = page.Point(1); Drag(1, p1.X, p1.Y, 80, -80, 0.4);
        Check("envelope: a point sets level and speed: " + page.PointText, synth.At(0, 37) > 74 && synth.At(0, 30) < 22 && synth.At(0, 38) == 64 && synth.At(0, 31) == 30);
        Push("LPF", 1); Check("type: filter 2 turns on and is chosen", page.IsOn(1) && synth.At(0, 56) == 1 && page.Chosen == 1);
        Push("THRU", 1); Check("type: off again, filter 1 shows", !page.IsOn(1) && page.Chosen == 0);
        Push("HPF"); Check("type: HPF, and the curve is high-pass", synth.At(0, 27) == 2); var c = new List<(float X, float Y)>(); page.Curve(c); Check("curve: stays inside its graph", c.Count > 20 && c.All(q => q.Y >= 200 && q.Y < FilterPage.Floor && q.X >= 54 && q.X <= 555) && c[0].X > 80);
        at = page.Dot(0); Drag(0, at.X, at.Y, 400, 0, 0.5); Check("type: HPF stops at 114", page.Cutoff(0) == 114 && synth.At(0, 28) == 114);
        Push("LFO", 1); Check("moved by the LFO: no envelope", page.MovedByLfo && !page.HasEnvelope && synth.At(0, 29) == 1);
        Push("+"); Check("velocity: one step up, kept in Yamaha's way", page.Velocity == "-2" && synth.At(0, 86) == 10);
        for (int i = 0; i < 3; i++) Push("+"); Check("velocity: across zero", page.Velocity == "+1" && synth.At(0, 86) == 1);
        Push("Element 3"); Check("element 3: its own values", page.Element == 2 && page.Cutoff(0) == 75);
        s.Receive(synth.Turn(2, 0, 1, 33)); Check("the synth's own cutoff moves the dot", page.Cutoff(0) == 33 && page.Dirty);
        int reads = log.Count; s.Receive(new byte[] { 0xF0, 0x43, 0x10, 0x35, 7, 0x20, 0, 0x10, 0, 50, 0xF7 }); synth.Data[37 + 36 + 224 + 20] = 99; Wait(2);
        Check("a change elsewhere is read in, and kept apart from the edit", s.Current.DifferenceFrom(s.Current) == 0 && s.CanUndo && s.Current.ToEditBuffer(0)[32 + 37 + 36 + 224 + 20] == 99 && s.Original.ToEditBuffer(0)[32 + 37 + 36 + 224 + 20] == 99 && s.Original.Cutoff(0, 0) == 75);
        synth.Data = FakeSy55.Make(1, "Solo"); s.Receive(new byte[] { 0xC0, 5 }); Wait(1);
        Check("another voice chosen on the synth: read in, element 1, nothing to undo", s.Current.Name == "Solo" && page.Element == 0 && !s.CanUndo && !s.IsEdited);
        Push("Save"); Check("save", saved == 1);
        synth.Data = Patch(); s.Read(); Wait(1); s.Watch = true; Wait(5); int chg = log.Count; Wait(5);
        Check("watching: says nothing while nothing changes, and no button goes dim", log.Count == chg && !s.Busy);
        synth.Data = FakeSy55.Make(2, "Brass"); Wait(3); // the SY55 doesn't say so
        Check("watching: another voice chosen on the synth shows within three seconds", s.Current.Name == "Brass" && page.HasVoice && !s.IsEdited && !s.CanUndo);
        synth.Data = Patch(); Wait(3); at = page.Dot(0); Drag(0, at.X, at.Y, 90, 0, 0.4); cut = page.Cutoff(0); Wait(6);
        Check("watching: an edit, undo and the original stay", cut > 80 && page.Cutoff(0) == cut && s.CanUndo && s.Original.Cutoff(0, 0) == 75 && synth.At(0, 28) == cut);
        int asked = synth.Asked; s.Read(); bool free = !s.Busy; Frame();
        Check("read while watching: a new start from the edit, and nothing is asked", free && synth.Asked == asked && s.Original.Cutoff(0, 0) == cut && !s.IsEdited && !s.CanUndo && synth.At(0, 28) == cut);
        at = page.Dot(0); Drag(0, at.X, at.Y, -60, 0, 0.3); Push("Compare"); s.Read(); Wait(3);
        Check("read while comparing: keeps what is heard", !s.Comparing && page.Cutoff(0) == cut && synth.At(0, 28) == cut && !s.IsEdited);
        synth.Data = FakeSy55.Make(2, "Brass"); s.Read(); Wait(3); Check("read just after another voice was chosen: that voice shows", s.Current.Name == "Brass" && s.Original.Name == "Brass");
        synth.Data = Patch(); Wait(3); at = page.Dot(0); Drag(0, at.X, at.Y, 90, 0, 0.4);
        Push("Compare"); Wait(5); Check("watching: leaves Compare alone", s.Comparing); var other = FakeSy55.Make(4, "Strings"); synth.Data = (byte[])other.Clone(); Wait(3); Check("watching: another voice ends Compare", !s.Comparing && s.Current.Name == "Strings" && synth.Data.SequenceEqual(other));
        synth.Data = Patch(); Wait(3); for (int k = 0; k < 12; k++) { at = page.Dot(0); Drag(0, at.X, at.Y, k % 2 == 0 ? 70 : -70, 0, 0.3); Wait(k * 0.17); if (synth.At(0, 28) != page.Cutoff(0)) cut = -1; } Check("watching: never undoes a drag", cut > 0);
        synth.AnswersEditBuffer = false; Wait(20); Check("watching: notices that it stopped answering", !s.Answers); synth.AnswersEditBuffer = true; Wait(8); Check("watching: and that it is back", s.Answers); s.Watch = false;
        synth.Data = Patch(); s.Read(); Wait(1); s.Read(); Frame(); at = page.Dot(0); Drag(0, at.X, at.Y, 60, 0); Wait(3);
        Check("a read under way doesn't undo a drag", page.Cutoff(0) > 77 && synth.At(0, 28) == page.Cutoff(0));
        Drag(0, 0, 0, 0, 0); at = page.Dot(0); // pinch from afar: far in while held
        page.Touch(2, now, at.X, at.Y, 0.02f); Frame(); page.Touch(2, now, at.X, at.Y, 0.02f); Frame(); for (int k = 0; k < 30; k++) { page.Touch(2, now, at.X - 5 * k, at.Y, -0.007f); Frame(); } page.Touch(2, now, at.X - 150, at.Y, 0.02f); Wait(0.1);
        Check("a pinch drags it from afar", page.Cutoff(0) < 75 && synth.At(0, 28) == page.Cutoff(0) && !s.Touched);
        page.Lost(2, now);
        void Ray(float x, float y, bool pinch) { page.Aim(3, now, x, y, pinch); Frame(); }
        at = page.Dot(0); for (int k = 0; k < 5; k++) Ray(at.X + 38, at.Y, false); for (int k = 0; k < 40; k++) Ray(at.X + 38 + 4 * k, at.Y, true); for (int k = 0; k < 30; k++) Ray(at.X + 194, at.Y, true);
        cut = page.Cutoff(0); for (int k = 1; k < 6; k++) Ray(at.X + 194 + 9 * k, at.Y + 5 * k, true); int nudged = page.Cutoff(0); for (int k = 0; k < 5; k++) Ray(at.X + 245, at.Y + 30, false); Wait(0.1);
        Check($"a pinch lets go without a nudge: {cut}, {nudged}, {page.Cutoff(0)}", cut > 70 && nudged > cut && page.Cutoff(0) == cut && synth.At(0, 28) == cut && !s.Touched); page.Lost(3, now);
        Check("compare says what it sent", log.Any(l => l.StartsWith("Compare, the voice as read: sent ") && l.Contains("E1 F1 n01=75")));
        if (Pictures != null)
        {
            var d = new Drawing(); int shot = 0;
            void Shoot() { page.Connected = true; page.Status = "SY55 connected"; page.Hint = "Press Setup, then Find Bluetooth."; page.Draw(d, now + 1); System.IO.File.WriteAllText(System.IO.Path.Combine(Pictures, "filter-" + ++shot + ".svg"), Svg(d)); }
            s.Read(); Wait(1); Shoot(); Push("LPF", 1); at = page.Dot(1); Drag(0, at.X, at.Y, -130, 0, 0.2); var p4 = page.Point(1); Drag(0, p4.X, p4.Y, -60, -150, 0.2); p4 = page.Point(6); Drag(0, p4.X, p4.Y, 0, 100, 0.2); Shoot();
            Push("LFO", 1); Push("Compare"); Shoot(); Push("Compare"); Push("THRU"); Push("THRU", 1); Shoot(); s.Forget(); Shoot();
        }
    }

    static string Pictures;
    static string Svg(Drawing d)
    {
        string C(int c) => "#" + c.ToString("X6"); var o = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' width='1240' height='680' viewBox='-20 -20 1240 680'><rect x='-20' y='-20' width='1240' height='680' fill='#A59E92'/>");
        foreach (var a in d.Areas.Where(a => a.Triangles.Count > 0).OrderBy(a => a.Layer))
        {
            o.Append($"<path fill='{C(a.Color)}' stroke='{C(a.Color)}' stroke-width='.3' d='");
            for (int i = 0; i < a.Triangles.Count; i += 3) { string P(int k) => FormattableString.Invariant($"{a.Corners[a.Triangles[i + k]].X:0.0} {a.Corners[a.Triangles[i + k]].Y:0.0}"); o.Append($"M{P(0)}L{P(1)}L{P(2)}Z"); }
            o.Append("'/>");
        }
        foreach (var t in d.Texts) o.Append(FormattableString.Invariant($"<text x='{t.X}' y='{t.Y + t.Size * 0.35f}' font-family='Liberation Sans' font-size='{t.Size}' fill='{C(t.Color)}' font-weight='{(t.Bold ? 700 : 400)}' text-anchor='{(t.Align < 0 ? "start" : t.Align == 0 ? "middle" : "end")}'>{t.Text}</text>"));
        return o.Append("</svg>").ToString();
    }

    // Cuts messages into packets as other devices may do it: any size, any time stamp, with or without
    // one before the F7, with clock in the middle and notes in between.
    static bool BluetoothPackets()
    {
        var random = new Random(5);
        for (int round = 0; round < 4000; round++)
        {
            var message = new byte[random.Next(3, 600)];
            for (int i = 0; i < message.Length; i++) message[i] = (byte)random.Next(128);
            message[0] = 0xF0; message[^1] = 0xF7;
            int size = random.Next(5, 200); bool stamped = random.Next(2) == 0;
            byte Stamp() => (byte)(0x80 | random.Next(4) switch { 0 => 0x77, 1 => 0x70, _ => random.Next(128) });
            var reader = new BlePacketReader(); var got = new List<byte[]>(); int broken = 0;
            var whole = new SysExAssembler(); whole.Message += got.Add; whole.Broken += () => broken++;
            var p = new List<byte>();
            void Flush() { whole.Feed(reader.Read(p.ToArray())); p.Clear(); }
            void Put(params byte[] bytes) { if (p.Count + bytes.Length > size) Flush(); if (p.Count == 0) p.Add(0x9A); p.AddRange(bytes); }
            for (int twice = 0; twice < 2; twice++)
            {
                Put(Stamp(), 0x90, 60, 100);
                foreach (byte b in message)
                {
                    if (random.Next(50) == 0 && b < 0x80) Put(Stamp(), 0xF8);
                    if (b == 0xF7 && !stamped) { Put(b); Flush(); }
                    else if (b >= 0x80) Put(Stamp(), b);
                    else Put(b);
                }
                Put(Stamp(), 0x80, 60, 0); Put(Stamp(), 62, 0);
            }
            Flush();
            if (broken > 0 || got.Count != 2 || !got[0].SequenceEqual(message) || !got[1].SequenceEqual(message)) return false;
        }
        return true;
    }

    static void Check(string what, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) _failed++; }

    static (Sy55Session s, List<string> log, Action run) Rig(FakeSy55 synth)
    {
        double now = 1; var log = new List<string>();
        var s = new Sy55Session(m => synth.Get(m, now)); s.Log += log.Add;
        return (s, log, () =>
        {
            for (int i = 0; i < 100000 && s.Busy; i++)
            {
                now += 1 / 72.0;
                foreach (var p in synth.Out.Where(p => p.at <= now).ToList()) { s.Receive(p.piece); synth.Out.Remove(p); }
                s.Tick(now);
            }
        });
    }

    // With a folder's name it also draws the panel there, as SVG.
    static int Main(string[] args)
    {
        if (args.Length > 0) Pictures = args[0];
        foreach (var (n, len) in new[] { (1, 192), (2, 313), (4, 555), (0, 620) })
        {
            var synth = new FakeSy55 { Data = FakeSy55.Make(n, "Test") }; var before = (byte[])synth.Data.Clone();
            var (s, log, run) = Rig(synth);
            s.FindSynth(); run();
            Check($"{n} elements: read, name and element count", s.Current != null && s.Current.Name == "Test" && s.Current.Elements == n);
            Check($"{n} elements: message is {len} bytes, as Yamaha lists", s.Current.ToEditBuffer(0).Length == len);
            if (n == 0) { s.Nudge(8); run(); Check("drum voice: cutoff is refused", synth.Data.SequenceEqual(before)); continue; }
            s.Nudge(-8); run();
            Check($"{n} elements: only the cutoffs changed", Enumerable.Range(0, before.Length).Count(i => before[i] != synth.Data[i]) == n);
            s.Restore(); run();
            Check($"{n} elements: restore brings every byte back", synth.Data.SequenceEqual(before) && log[^1].Contains("agrees"));
            s.Sweep(); run();
            Check($"{n} elements: after a sweep the synth agrees and is back", log[^1].Contains("agrees") && synth.Data.SequenceEqual(before));
        }
        {
            var (s, log, run) = Rig(new FakeSy55 { Data = FakeSy55.Make(4, "Pad"), Device = 11 });
            s.FindSynth(); run(); Check("found on device number 12", s.Device == 11);
            s.Soak(); run(); Check("100 clean reads pass: " + log[^1], s.Good == 100 && log[^1].StartsWith("PASS"));
        }
        {
            var synth = new FakeSy55 { Data = FakeSy55.Make(4, "Pad") }; var (s, log, run) = Rig(synth);
            s.FindSynth(); run(); synth.DamageEvery = 10; synth.DropEvery = 25;
            s.Soak(); run(); Check("damaged and lost dumps are counted: " + log[^1], s.BadData >= 8 && s.NoAnswer == 4 && log[^1].StartsWith("NOT YET"));
        }
        {
            // As on the Quest: nothing comes back for the first request after connecting.
            var (s, log, run) = Rig(new FakeSy55 { Data = FakeSy55.Make(2, "Pad"), Deaf = 1 });
            s.FindSynth(); run(); Check("first request lost: " + log[0], s.Device == 0 && s.Current != null && log[0].Contains("on try 2"));
            (s, log, run) = Rig(new FakeSy55 { Data = FakeSy55.Make(2, "Pad"), Deaf = 4 });
            s.FindSynth(); run(); Check("deaf until the stored voices are asked for: still found", s.Device == 0 && s.Current != null && !log.Any(l => l.Contains("edit buffer")));
        }
        {
            var (s, log, run) = Rig(new FakeSy55 { Data = FakeSy55.Make(4, "Pad"), AnswersEditBuffer = false });
            s.FindSynth(); run(); Check("says so if only stored voices answer", s.Device == -1 && log[^1].Contains("not for the edit buffer"));
        }
        {
            var (s, log, run) = Rig(new FakeSy55 { Data = FakeSy55.Make(4, "Pad"), Device = 99 });
            s.FindSynth(); run(); Check("no synth: ends with things to check", log[^1].StartsWith("No answer"));
            s.Nudge(8); run(); Check("nothing is sent before it is found", log[^1].Contains("Find SY55"));
        }
        {
            var synth = new FakeSy55 { Data = FakeSy55.Make(2, "Ana CP"), TakesVoices = false }; var before = (byte[])synth.Data.Clone();
            var (s, log, run) = Rig(synth);
            s.FindSynth(); run(); s.Nudge(-8); run(); s.Restore(); run();
            Check("a synth that ignores whole voices still gets its cutoffs back: " + log[^4], synth.Data.SequenceEqual(before) && log[^4].Contains("2 bytes differ: E1 cutoff 1") && log[^1].Contains("Protect"));
        }
        {
            var p = new PressTracker();
            Places();
            Filters();
            Check("bluetooth packets: every sysex comes out whole", BluetoothPackets());
            Check("press: needs to come from the front", !p.Step(-0.01f, true) && !p.Step(0.02f, true) && !p.Step(0f, true) && p.Step(-0.007f, true));
            Check("press: once until lifted", !p.Step(-0.01f, true) && !p.Step(0.006f, true) && p.Step(-0.007f, true));
        }
        {
            var k = new PanelKeeper(); double now = 0; int moved;
            int Look(double seconds, V head, V gaze) { moved = 0; for (double end = now + seconds; now < end; now += 1 / 72.0) if (k.Step(now, head, gaze)) moved++; return moved; }
            bool Near(V head) => V.Distance(k.Position, head) < 0.6f;
            V low = new(0, 0.1f, 0), real = new(1, 1.2f, 1), fwd = V.UnitZ;
            Check("panel: waits for tracking", Look(3, V.Zero, fwd) == 0);
            Look(3, low, fwd);
            Check("panel: settles", Look(2, low, fwd) == 0);
            Look(3, real, fwd); // the headset finds its place after the panel has settled: the bug
            Check("panel: comes along when the headset finds its place late", Near(real));
            Check("panel: stays while you look down at the keys", Look(5, real, V.Normalize(new V(0, -1.3f, 1))) == 0);
            Look(0.5, real, -fwd); Check("panel: a glance away doesn't move it", Look(2, real, fwd) == 0);
            Look(4, real, -fwd); Check("panel: turn round and it follows", k.Position.Z < real.Z);
            Check("panel: looking straight up gives no nonsense", Look(4, real, V.UnitY) > 0 && Near(real));
        }
        {
            Check("ray: hits where it points", PanelRay.Hit(new V(0.1f, 0, -0.5f), V.Normalize(new V(0, 0.1f, 0.5f)), out float x, out float y) && Math.Abs(x - 0.1f) < 0.001f && Math.Abs(y - 0.1f) < 0.001f);
            Check("ray: not from behind, not pointing away", !PanelRay.Hit(new V(0, 0, 0.1f), V.UnitZ, out _, out _) && !PanelRay.Hit(new V(0, 0, -0.5f), -V.UnitZ, out _, out _));
        }
        Console.WriteLine(_failed == 0 ? "All passed." : _failed + " failed.");
        return _failed;
    }
}
