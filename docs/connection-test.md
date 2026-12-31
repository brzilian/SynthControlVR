# Connection test

The gate: **100 four-element voices read over Bluetooth with none damaged or missing.** If Bluetooth
can't do that, the app uses USB.

The test only changes the SY55's edit buffer, the working copy you hear. It never writes to a stored
voice. Choosing the voice again on the SY55 brings the stored one back. If you have an edit there that
you haven't stored, store it first.

## 1. The SY55 and the cables

1. On the SY55, in Utility, set **Device Number** to **1**. It must not be *off* (owner's manual, p. 136).
2. Choose a normal voice with **4 elements**, in voice play mode. Not 63 or 64: those are drums.
3. Connect **both** directions: SY55 MIDI OUT to the interface's IN, and its OUT to the SY55's MIDI IN.

## 2. The Unity project

Use Unity 6.7 and Meta XR SDK 210, as for LiveVR. The Unity project lives inside your copy of this repo, in
its `unity` folder, so there are no scripts to copy.

1. Get the repo. These paths are for a drive called `1Tb`; use your own folder, but not one that iCloud syncs:

   ```zsh
   cd /Volumes/1Tb/UnityProjects
   git clone https://github.com/brzilian/SynthControlVR.git
   ```

2. In Unity Hub, make a new project called `SynthTemp` in
   `/Volumes/1Tb/UnityProjects/SynthControlVR`, from the **Universal 3D** template. Hub can't
   make a project in a folder that already has files, so this one is moved in later.
3. Install both packages in it, from **Package Manager > My Assets**:
   - **Meta XR All-in-One SDK**
   - **MIDI Plugin for Mobile and Desktop**, **2.0.3 or newer**: older ones crash on Quest 3 with Unity 6. Leave it
     in `Assets/MIDI`, because that folder is kept out of git.
4. Quit Unity, then merge the project into the repo:

   ```zsh
   cd /Volumes/1Tb/UnityProjects/SynthControlVR && ditto SynthTemp unity
   ```

5. In Unity Hub, **Add > Add project from disk** and choose the `unity` folder in `SynthControlVR`. Open that one from now
   on. Once it works, you can delete `SynthTemp`. Then do **steps 4 to 8 of part 5** and **steps 1 to 4 of
   part 6** in the [LiveVR setup](https://github.com/brzilian/LiveVR/blob/main/docs/setup.md#5-unity-project), with
   three differences: leave **Hand Tracking Frequency** on **Low**, not High, set **Hand Tracking Support** to
   **Controllers And Hands**, and ignore **Internet Access**.
6. **Project Settings > Player > Android > Other Settings > Scripting Define Symbols**: add
   `FEATURE_ANDROID_COMPANION_DEVICE` and press Apply. The plugin uses it to find Bluetooth on the Quest.
   **If you build with a Meta Quest build profile that has its own Player settings**, add it there instead: select the
   profile in **File > Build Profiles** and use the Player settings shown in it. It doesn't read the project's.
7. In the same place, check that **Application Entry Point** is **GameActivity** only.
8. In the scene, **GameObject > Create Empty**, name it `Connection Test`, and add the **ConnectionTest**
   component. Its **Material** fills in by itself with `Lit`. Save the scene and add it in **File > Build Profiles**.

**To get a new version:** `cd /Volumes/1Tb/UnityProjects/SynthControlVR && git pull`, then click the Unity window. It compiles by itself.

## 3. On the Mac first, by USB

This checks the cables and the SY55 before Bluetooth comes into it.

1. Connect the U6MIDI Pro to the Mac, and the SY55 to it. Close other music software.
2. Open **Window > SynthControl > Connection Test** and press **Play** in it. The buttons and the log show in that
   window. The Game view may stay black: Unity can't start a headset on a Mac.
3. If it isn't sending to the U6MIDI Pro port the SY55 is on, press **Next port**.
4. Press **Find SY55**. It shows the voice's name. This can take up to half a minute if the device number isn't 1.
5. Hold a key and press **Cutoff -** and **Cutoff +**. You should hear it. If the log says a filter is
   THRU, choose another voice and press **Read voice**.
6. Press **Sweep**, then **Restore**, then **Read x100**.

## 4. On the Quest, by Bluetooth

1. In CME's **WIDI app**, set the H4MIDI WC's WIDI Core to **Force Peripheral**. In **HxMIDI Tools**, check that
   Bluetooth goes to the MIDI OUT you use, and that MIDI IN goes to Bluetooth.
2. Disconnect it from the Mac and phone, and close those apps. It only takes one connection.
3. Move the SY55's cables to the H4MIDI WC.
4. Connect the Quest by USB, **Build And Run**, then unplug it. Allow the permissions it asks for.
5. The panel settles in front of you after a moment, and comes back if you turn or walk away. Press
   buttons with an index finger, straight in, or point and pinch. A controller works too: point and pull the
   trigger. The blue line on the panel says what is being tracked.
6. Press **Find Bluetooth** and choose the WIDI device in the system's list. When the log says
   *Sending to*, press **Find SY55**, and go on as on the Mac.

## 5. What to report

- The **Read x100** line, from the Mac and from the Quest. It starts with **PASS** or **NOT YET**.
- What **Sweep** says about reading back.
- Hold a chord and press **Restore**. Does the sound cut off?
- Change a value with the SY55's own buttons. Does the log say *The SY55 sent an edit of its own*?
- Does the cutoff follow smoothly, or lag?

The log is also saved on the headset. With the Quest connected, this copies it to the Mac. Put your
project's **Package Name** (Player > Other Settings) in place of the example:

```zsh
adb pull /sdcard/Android/data/com.example.app/files/connection-test.txt
```

## If something goes wrong

| What you see | Try |
| --- | --- |
| Compile errors in `MidiPluginLink.cs` | The plugin isn't imported, or changed its functions. Note the first error |
| Compile errors in `Pointers.cs` | The Meta Interaction SDK isn't installed |
| The app closes at once on the Quest | Check the plugin version and the entry point in part 2 |
| No list opens, or the WIDI device isn't in it | Force Peripheral, and disconnect every other device. Check the define symbol, then build again |
| *No answer* on the Quest, but it worked on the Mac | The routing in HxMIDI Tools, in both directions |
| **Play note** sounds, but *Find SY55* gets no answer | Long messages are being lost. Send the log: it says what happened to the *Bluetooth packet size* |
| An interface is missing from the Mac's list of ports | Connect it first, then quit and reopen Unity |
| It says *Pairing* after *No answer* | Accept if the Quest asks, wait for *ready ... paired*, then press **Find SY55** again |
| **Play note** doesn't sound and MIDI OUT never blinks | Nothing leaves the Quest. Check the port in the status line, then send the log |
| Cutoff works, but *No answer* or failed reads | The cable from the SY55's MIDI OUT |
| The blue line says *no hand in the scene* | The Interaction SDK rig is missing from the scene, LiveVR setup part 6, step 3 |
| It says *not tracked* | Put the controllers down and hold your hands in view. Check that hand tracking is on in the headset's settings |
| The panel moves with your head, or you seem to drift | Something is moving the camera rig. The log should say *Walking switched off* at the start |
| Pink or missing blocks | Set **Material** on ConnectionTest to URP's `Lit` |
| No text on the panel | **Window > TextMeshPro > Import TMP Essential Resources** |
| The panel isn't in front of you | Look around for a second or two: it comes back. If it doesn't, send the log |
