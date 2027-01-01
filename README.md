# SynthControlVR

A mixed reality patch editor for hardware synths on Meta Quest 3. Look at the synth, and a panel
opens above it. The first synth is the Yamaha SY55; the Roland D-50 comes later.

**Now: milestone 4, the first real panel.** The [filter section](docs/filter-panel.md) edits the SY55 live. Passed before:

1. [Connection](docs/connection-test.md): 300 of 300 four-element voices read over Bluetooth, without a computer.
2. [Anchor](docs/anchor-test.md): a printed marker keeps the outline on the real SY55. Over 30 minutes and
   three headset breaks it was 2.3 mm off on average and 6.3 mm at worst.
3. Mockups: layout C, a curve and an envelope to shape by hand.

| Folder | What it is |
| --- | --- |
| `unity/Assets/SynthControl/Scripts/Core` | SY55 messages, editing, the filter page and its drawing. Plain C#, no Unity |
| `unity/Assets/SynthControl/Scripts/Midi` | The only file that uses the MIDI plugin |
| `unity/Assets/SynthControl/Scripts/Place` | Finds the marker and anchors the synth |
| `unity/Assets/SynthControl/Scripts/Panel` | Shows a page on the panel |
| `unity/Assets/SynthControl/Scripts/Test` | Starts everything, and the test panel behind Setup |
| `unity/Assets/SynthControl/Plugins/Android` | Our own Bluetooth MIDI connection for the Quest |
| `tools/make-marker.py` | Makes the printed marker |
| `tools/ble-check` | Runs that connection against stand-ins for Android |
| `tools/core-check` | Runs Core against a simulated SY55 |
| `tools/compile-check` | Compiles the Unity scripts without Unity |

The MIDI plugin is a paid Asset Store package. It is not in this repo and must not be committed.

## Checks

```zsh
dotnet run --project tools/core-check
mkdir -p /tmp/ble && javac -d /tmp/ble $(find tools/ble-check unity/Assets/SynthControl/Plugins/Android -name '*.java')
java -cp /tmp/ble net.olivetreedesign.synthcontrol.Check
dotnet build tools/compile-check
dotnet build tools/compile-check --no-incremental -p:Device=true
```
