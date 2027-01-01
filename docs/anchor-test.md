# Anchor test

The gate: **the marker stays within 1 cm of where the app says it is, for 30 minutes and after taking the
headset off and on.** It uses the same app and scene as the [connection test](connection-test.md). There is
nothing to add in Unity.

## 1. The marker

1. Print [sy55-marker.pdf](sy55-marker.pdf) at **100%** (*actual size*) on plain matte paper.
2. Check that the line under it measures 6.0 cm.
3. Cut along the dashed line and stick it flat on the SY55's top panel, where your hands and the display don't
   cover it. Tape the white border only.

## 2. Place the SY55

1. **Build And Run**, then sit where you play. The room should be well lit.
2. Press **Find marker**. The first time, allow *spatial data*.
3. Look at the marker from about 50 cm, until the log says *Marker found*.
4. Put one index fingertip on the SY55's **top front left corner**. Hold it there and **pinch with the other
   hand**. Then do the same on the **top front right corner**.
   A small amber ball marks the left corner once the app has it.
5. An outline appears on the synth, an amber square on the marker, and the panel moves above the synth.

The corners are only needed once. After that, *Find marker* is enough. The outline is a plain box with
Yamaha's measurements, 911 x 325 x 90 mm, so only its front edge has to fit exactly.

## 3. Measure

1. Press **Check drift** and look at the marker. The first value should be a few millimeters.
2. Press **Check for 30 min** and play. Look at the marker about once a minute. It ends with **PASS** or
   **NOT YET**.
3. Take the headset off for a minute and put it back on. It checks by itself.
4. Close the app and open it again. The outline should come back without *Find marker*.

When the outline is off by more than 3 mm, it moves back to the marker after the check. This matters most
after the headset was off, because the Quest then finds the anchor again a few millimeters away. The value in
the log is always from **before** the correction. *Anchor alone* is what it would be with no corrections.

The Quest sometimes reports the marker half a meter from where it is. The app ignores that while it also sees the
marker in its usual place. After you really move the SY55, it follows, but only after looking a little longer.

Each check compares the marker, as the headset sees it now, with where the anchor says it should be. Part of
any difference is the headset's own reading of the marker.

## 4. What to report

- Does the amber square sit on the marker? Does the front edge of the outline sit on the synth?
- Does either of them move or shake while you play?
- A comfortable panel height: set it with **Panel up** and **Panel down**. It is saved, and the log has it.
- The log, copied to the Mac as in the connection test.

## If something goes wrong

| What you see | Try |
| --- | --- |
| *Can't see the marker* | Move closer, add light, and keep the white border in view |
| Nothing happens after allowing *spatial data* | Press **Find marker** again |
| The corners are the wrong distance apart | Keep both hands in view. Touch the outer corners of the case, not the keys |
| The outline is off, but the amber square is right | Press **Touch corners** and do them again |
| The panel is out of reach | Press **Forget place**. It comes back to you |
