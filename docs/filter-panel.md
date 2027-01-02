# Milestone 4: the filter panel

The first part of the real editor: layout C, working on the SY55 that is in front of you.

## Start

1. `git pull`, then open the project in Unity and choose **Build And Run**.
2. The filter panel shows first. Once only, press **Setup**, then **Find Bluetooth**, and choose the WIDI device.
   After that the app connects by itself at every start, finds the SY55 and reads the voice.
3. Choose a voice whose filter is on. Most AWM pads and basses have one.

If it says that the interface doesn't answer, something else holds its one connection, usually the Mac.

## What to try

Hold a chord, or let a sequence play, and:

| Do | Should happen |
| --- | --- |
| Press a fingertip into dot 1, slide sideways | Cutoff follows, in the sound and in the number. No jump when you touch |
| Lift the finger | The value stays where it was |
| Press the dot, slide up | Resonance rises, and cutoff stays (the first direction holds) |
| Move slowly | The value moves about a third as far as the finger, for fine steps |
| Pinch at a dot from your chair | The same, from a distance |
| Drag an envelope point | Up is the level, left is faster |
| LPF under Filter 2 | A second dot, and its own envelope |
| **Undo** | Takes back one drag or press at a time |
| **Compare** | The voice as it was read; press again for your edit |
| Turn cutoff on the SY55 itself | The dot follows |
| Choose another voice on the SY55 | The panel follows within three seconds. It looks at the SY55 every two seconds, because the SY55 doesn't say so |
| **Save** | Writes a .syx on the headset. Nothing is stored in the SY55 |

Worth telling: whether held notes stop at **Read**, which controls you missed or hit by accident, and
whether you would rather touch or pinch.

## Held notes

Tested on the SY55 on 2027-01-01: notes keep sounding through **Compare** and through the look every two
seconds, but **Read** stopped them. Why Read differs isn't known, because it asked the SY55 the same thing.
**Read** now takes the voice that the panel already knows and sends nothing, unless the SY55 has stopped answering.

To check: hold a chord, change the cutoff and press **Read**. The notes should go on, and **Undo** and
**Compare** go dim, because the sound as it is now is the new starting point.

## Afterwards

```zsh
adb pull /sdcard/Android/data/<package name>/files/connection-test.txt .
adb pull /sdcard/Android/data/<package name>/files/voices .
```

Every drag is in the log with its values before and after. **Setup** has the old test buttons and the log;
**Edit filter**, at its top right, goes back.

Without a headset, `dotnet run --project tools/core-check <folder>` draws the panel as SVG.
