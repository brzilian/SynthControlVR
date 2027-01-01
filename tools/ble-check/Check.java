package net.olivetreedesign.synthcontrol;
import android.bluetooth.*; import java.io.ByteArrayOutputStream; import java.util.*;
/** Runs the Bluetooth sender against stand-ins for Android. See README for the command. */
public class Check {
  public static abstract class MidiOutputDevice { }  // the plugin's device, found by the end of its name
  static int failed; static void check(String what, boolean ok) { System.out.println((ok ? "ok    " : "FAIL  ") + what); if (!ok) failed++; }
  public static class Plugin { HashMap<String, Object> a = new HashMap<>(); }
  // Reads packets by the Bluetooth MIDI rules, written separately from the sender.
  static byte[] unpack(List<byte[]> ps) { ByteArrayOutputStream o = new ByteArrayOutputStream(); boolean in = false;
    for (byte[] p : ps) { if (p.length > 20 || p.length < 2 || (p[0] & 0xC0) != 0x80) return null; int i = 1;
      while (i < p.length) { int b = p[i] & 0xFF; if (b < 0x80) { o.write(b); i++; } else { if (i + 1 >= p.length) return null; int s = p[i + 1] & 0xFF; if (s < 0x80) return null; if (in != (s == 0xF7)) return null; in = s == 0xF0; o.write(s); i += 2; } } }
    return o.toByteArray(); }
  static String log() { StringBuilder s = new StringBuilder(); for (String l; !(l = BleMidiSender.poll()).isEmpty(); ) s.append(l).append("; "); return s.toString(); }
  public static void main(String[] args) throws Exception {
    boolean all = true; for (int n = 2; n < 700; n++) { byte[] m = new byte[n]; for (int i = 0; i < n; i++) m[i] = (byte) (i * 7 & 0x7F); m[0] = (byte) 0xF0; m[n - 1] = (byte) 0xF7; for (long t : new long[] { 0, 127, 8191 }) all &= Arrays.equals(m, unpack(BleMidiSender.pack(m, 20, t))); }
    check("sysex of every length up to 700 survives packing", all);
    byte[] note = { (byte) 0x90, 60, 100 }; check("a note is one packet of 5", BleMidiSender.pack(note, 20, 5).size() == 1 && BleMidiSender.pack(note, 20, 5).get(0).length == 5);
    BluetoothGatt theirs = new BluetoothGatt(), ours = new BluetoothGatt(); theirs.device = new BluetoothDevice(); theirs.device.next = ours; ours.device = theirs.device; ours.readBusy = true;
    Plugin plugin = new Plugin(); plugin.a.put("X", new Out(theirs));
    BleMidiSender.open(plugin, "X", null); check("not ready before MIDI is found", !BleMidiSender.ready());
    ours.callback.onConnectionStateChange(ours, 0, 2); ours.callback.onServicesDiscovered(ours, 0);
    ours.readBusy = false; log(); check("a refused first read is tried again", ours.reads == 1 && !BleMidiSender.ready());
    ours.callback.onCharacteristicRead(ours, null, 0); check("notifications come after the read", ours.notifies == 1 && !BleMidiSender.ready());
    BleMidiSender.send(note); check("nothing leaves before that", ours.wrote.isEmpty());
    ours.callback.onDescriptorWrite(ours, null, 0); check("then what waited leaves", BleMidiSender.ready() && ours.wrote.size() == 1);
    ours.busy = false; ours.callback.onCharacteristicWrite(ours, null, 0); ours.wrote.clear();
    String l = log(); System.out.println("      " + l); check("the log says so", l.contains("not paired"));
    byte[] request = new byte[31]; request[0] = (byte) 0xF0; request[30] = (byte) 0xF7; BleMidiSender.send(request); BleMidiSender.send(note);
    check("one write at a time", ours.wrote.size() == 1);
    for (int i = 0; i < 5; i++) { ours.busy = false; ours.callback.onCharacteristicWrite(ours, null, 0); }
    check("all sent, in order", ours.wrote.size() == 3 && Arrays.equals(unpack(ours.wrote.subList(0, 2)), request) && ours.wrote.get(2)[2] == (byte) 0x90); log();
    ours.busy = false; BleMidiSender.send(note); Thread.sleep(550); check("notices when Android never answers", log().contains("no answer"));
    ours.busy = false; ours.answer = 133; BleMidiSender.send(note); check("reports a refusal", log().contains("error 133"));
    ours.callback.onCharacteristicChanged(ours, null, new byte[] { 1, 2, 3 }); ours.callback.onCharacteristicChanged(ours, null, new byte[] { 4 });
    check("hands over what came in, once", Arrays.equals(BleMidiSender.receive(), new byte[] { 0, 3, 1, 2, 3, 0, 1, 4 }) && BleMidiSender.receive().length == 0);
    ours.answer = 0; ours.busy = false; check("pairs when asked", BleMidiSender.pair() && !BleMidiSender.pair()); log();
    ours.device.bond = 12; l = log(); check("reads again once paired", l.contains("paired") && ours.reads == 2 && !BleMidiSender.ready());
    ours.callback.onCharacteristicRead(ours, null, 0); ours.callback.onDescriptorWrite(ours, null, 0); check("ready again after pairing", BleMidiSender.ready() && !BleMidiSender.pair());
    ours.callback.onConnectionStateChange(ours, 8, 0); check("not ready once disconnected", !BleMidiSender.ready());
    ours.callback.onConnectionStateChange(ours, 0, 2); ours.callback.onServicesDiscovered(ours, 0); ours.callback.onCharacteristicRead(ours, null, 0); ours.callback.onDescriptorWrite(ours, null, 0); check("comes back after a drop", BleMidiSender.ready());
    for (int i = 0; i < 3; i++) ours.callback.onConnectionStateChange(ours, 8, 0); check("gives up in the end", !BleMidiSender.send(note));
    BluetoothGatt known = new BluetoothGatt(); BluetoothDevice again = new BluetoothDevice(); again.next = known; known.device = again; BluetoothAdapter.it.device = again;
    BleMidiSender.openAddress("A", true, null); check("by address: on its way", !BleMidiSender.idle() && !BleMidiSender.ready() && BluetoothAdapter.it.type == 1);
    known.callback.onConnectionStateChange(known, 133, 0); check("by address: a failed try ends at once, for the next one", BleMidiSender.idle()); log();
    BleMidiSender.openAddress("A", false, null); known.callback.onConnectionStateChange(known, 0, 2); known.callback.onServicesDiscovered(known, 0); known.callback.onCharacteristicRead(known, null, 0); known.callback.onDescriptorWrite(known, null, 0);
    check("by address: ready, and says which device", BleMidiSender.ready() && BleMidiSender.address().equals("A") && BluetoothAdapter.it.type == 0);
    known.callback.onConnectionStateChange(known, 8, 0); check("by address: a lost connection is tried again", !BleMidiSender.idle() && !BleMidiSender.ready());
    System.out.println(failed == 0 ? "All passed." : failed + " failed."); System.exit(failed); }
}
