# SynthControlVR

A mixed reality patch editor for hardware synths on Meta Quest 3. Look at the synth, and a panel
opens above it. The first synth is the Yamaha SY55; the Roland D-50 comes later.

**Now: milestone 1, the connection test.** A bare app that reads the SY55's current voice over
Bluetooth and moves its filter cutoff, without a computer. It has not been tried on real hardware yet.
Follow [docs/connection-test.md](docs/connection-test.md).

| Folder | What it is |
| --- | --- |
| `unity/Assets/SynthControl/Scripts/Core` | SY55 messages and the test's logic. Plain C#, no Unity |
| `unity/Assets/SynthControl/Scripts/Midi` | The only file that uses the MIDI plugin |
| `unity/Assets/SynthControl/Scripts/Test` | The test panel |
| `unity/Assets/SynthControl/Plugins/Android` | Our own Bluetooth MIDI sender for the Quest |
| `tools/ble-check` | Runs that sender against stand-ins for Android |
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
