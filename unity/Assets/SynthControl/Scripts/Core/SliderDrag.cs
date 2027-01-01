using System;
using System.Collections.Generic;

namespace SynthControl.Core
{
    /// <summary>
    /// The press-and-drag gesture for one fingertip on one slider. Pure logic with no Unity
    /// calls, so tools/core-check can run it against made-up finger paths. Copied from LiveVR.
    ///
    /// Press down on the slider with one finger and slide. Brushing the surface does nothing;
    /// the finger has to go as deep as for a button. The value moves with the finger and never
    /// jumps to where it landed. Slow movement counts for less than fast movement, so small
    /// corrections are easy and a full sweep still takes one stroke.
    /// There is nothing solid to stop the finger, so letting go must not nudge the value:
    ///  - Lifting: the value freezes as soon as the finger starts to come up, before the
    ///    touch ends 12 mm above where it began.
    ///  - Dropping the hand down through the panel: the touch ends, and the last moment of
    ///    movement (the drop itself) is taken back.
    ///
    /// A dial can be tapped as well as dragged (<see cref="Tappable"/>). In the air a tapping finger
    /// can slide well over 4 mm along the panel on its way in and out, so distance alone doesn't tell the two
    /// apart. There, a drag begins once the finger has stayed in for a moment, or has clearly gone
    /// further along than in.
    /// </summary>
    public sealed class SliderDrag
    {
        public enum Phase { Idle, Armed, Held }

        // Heights are the finger pad above the slider's surface, meters.
        public const float HoverHeight = 0.05f;
        /// <summary>The value freezes this far above the depth where the press began, and the touch ends at LiftBy.</summary>
        public const float FreezeBy = 0.006f, LiftBy = 0.012f;
        /// <summary>This far below the depth where the press began, the hand has dropped through the panel.</summary>
        public const float DropBy = 0.034f;
        /// <summary>Movement before the value starts to follow, so a touch alone changes nothing.</summary>
        public const float Slop = 0.004f;
        /// <summary>Finger speeds, m/s: at or below Slow the value moves by SlowGain of the finger's distance, from Fast up by all of it.</summary>
        public const float SlowSpeed = 0.05f, FastSpeed = 0.30f;
        /// <summary>On a tappable control: a press this long is a drag as soon as it moves by Slop.</summary>
        public const float SettleSeconds = 0.20f;
        /// <summary>Before that, it takes this much movement, and more along the panel than this share of the way in.</summary>
        public const float StrokeSlop = 0.012f, StrokeShare = 1.2f;
        /// <summary>A finger that has come up this far from its deepest is on its way out.</summary>
        public const float RisenBy = 0.003f;
        /// <summary>The longest press that is a tap, and how far a drag may have moved the value in it before it was clear that it is one.</summary>
        public const float TapSeconds = 0.45f, TapNudge = 0.004f;
        const float SpeedSmoothing = 0.06f; // seconds
        /// <summary>A bigger step in one frame is a tracking glitch, not a finger.</summary>
        public const float GlitchStep = 0.05f;
        public const float DropUndoSeconds = 0.15f;
        /// <summary>Hand tracking may lose the finger this long without ending the touch.</summary>
        public const float LostSeconds = 0.25f;

        /// <summary>How far below the surface the finger must press to take hold, meters. 0 for a panel on a desk.</summary>
        public float PressDepth = 0.006f;
        /// <summary>Share of the finger's movement that counts when it moves slowly. 1 = always follow the finger exactly.</summary>
        public float SlowGain = 0.35f;

        /// <summary>Taps mean something here, so tell them from drags and leave the value alone.</summary>
        public bool Tappable;

        public Phase State { get; private set; }
        /// <summary>The touch that just ended was a tap. Only on a tappable control.</summary>
        public bool Tapped { get; private set; }

        float _anchor, _total, _lastSeen, _speed;
        float _pressedAt, _pressHeight, _lowest;
        bool _moving, _frozen, _stroke;
        readonly Queue<KeyValuePair<float, float>> _recent = new Queue<KeyValuePair<float, float>>(); // time, total

        /// <summary>
        /// Feed one frame. <paramref name="along"/> is the finger's position on the slider's axis.
        /// Returns how far to move the value this frame, in meters along that axis.
        /// </summary>
        public float Step(float now, float height, bool inside, float along)
        {
            float dt = now - _lastSeen;
            _lastSeen = now;
            switch (State)
            {
                case Phase.Idle:
                    // Only from above: a hand coming in from the side or from below never arms.
                    if (inside && height > 0f && height < HoverHeight) State = Phase.Armed;
                    return 0f;

                case Phase.Armed:
                    if (!inside || height >= HoverHeight) State = Phase.Idle;
                    else if (height <= -PressDepth)
                    {
                        State = Phase.Held;
                        _anchor = along;
                        _total = _speed = 0f;
                        _moving = _frozen = _stroke = Tapped = false;
                        _pressedAt = now;
                        _pressHeight = _lowest = height;
                        _recent.Clear();
                    }
                    return 0f;
            }

            _lowest = Math.Min(_lowest, height);
            // Quick taps barely leave the surface in between, so a tap is over as soon as the finger is out.
            if (Tappable && height > Math.Max(0f, FreezeBy - PressDepth) && now - _pressedAt <= TapSeconds
                && !_stroke && Math.Abs(_total) < TapNudge)
            {
                State = Phase.Idle;
                Tapped = true;
                return -_total;
            }
            if (height > LiftBy - PressDepth)
            {
                State = Phase.Idle;
                return 0f;
            }
            if (height < -DropBy - PressDepth)
            {
                State = Phase.Idle;
                float before = _recent.Count > 0 ? _recent.Peek().Value : 0f;
                return before - _total;
            }
            if (height > FreezeBy - PressDepth)
            {
                _frozen = true;
                return 0f;
            }
            float delta = along - _anchor;
            if (_frozen || Math.Abs(delta) > GlitchStep)
            {
                // Pick up from here without a jump.
                _frozen = false;
                _anchor = along;
                delta = 0f;
            }
            else if (!_moving)
            {
                if (!Begins(now, height, Math.Abs(delta))) return 0f;
                _moving = true;
                _anchor = along;
                // A stroke gets back what was held back to be sure of it, so it feels like one on a fader.
                delta = _stroke ? delta - Math.Sign(delta) * Slop : 0f;
                if (_stroke) _speed = delta / Math.Max(dt, now - _pressedAt);
            }
            _anchor = along;
            delta *= Gain(delta, dt);
            _total += delta;
            _recent.Enqueue(new KeyValuePair<float, float>(now, _total));
            // Keep the newest entry that is at least DropUndoSeconds old at the front.
            while (_recent.Count > 1 && now - SecondTime() >= DropUndoSeconds) _recent.Dequeue();
            return delta;
        }

        bool Begins(float now, float height, float along)
        {
            if (!Tappable) return along >= Slop;
            if (along >= StrokeSlop && along >= StrokeShare * (_pressHeight - _lowest)) return _stroke = true;
            return along >= Slop && now - _pressedAt >= SettleSeconds && height - _lowest <= RisenBy;
        }

        float Gain(float delta, float dt)
        {
            if (dt <= 0f) return SlowGain;
            // Smoothed with its sign, so tracking jitter back and forth reads as standing still.
            if (!_stroke || _total != 0f) _speed += (delta / dt - _speed) * (1f - (float)Math.Exp(-dt / SpeedSmoothing));
            float t = Math.Min(1f, Math.Max(0f, (Math.Abs(_speed) - SlowSpeed) / (FastSpeed - SlowSpeed)));
            return SlowGain + (1f - SlowGain) * t;
        }

        float SecondTime()
        {
            var e = _recent.GetEnumerator();
            e.MoveNext();
            e.MoveNext();
            return e.Current.Key;
        }

        /// <summary>Feed a frame in which the finger isn't tracked.</summary>
        public void Lost(float now)
        {
            if (State == Phase.Held && now - _lastSeen <= LostSeconds) _frozen = true;
            else State = Phase.Idle;
        }

        public void Cancel() => State = Phase.Idle;
    }
}
