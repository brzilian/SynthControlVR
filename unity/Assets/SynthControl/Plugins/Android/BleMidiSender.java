package net.olivetreedesign.synthcontrol;

import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothGatt;
import android.bluetooth.BluetoothGattCallback;
import android.bluetooth.BluetoothGattCharacteristic;
import android.bluetooth.BluetoothGattService;
import android.content.Context;
import android.os.Build;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

/**
 * Sends Bluetooth MIDI over a connection of its own. The MIDI plugin still finds the device and
 * receives from it, but on the Quest 3 nothing it sends comes out, and it hides why. This keeps one
 * write under way at a time, waits for Android's answer, and puts every problem in a log.
 */
public final class BleMidiSender {
    static final UUID SERVICE = UUID.fromString("03b80e5a-ede8-4b33-a751-6ce34ec4c700");
    static final UUID MIDI = UUID.fromString("7772e5db-3868-4112-a1a9-f2669d106bf3");
    /** Fits Bluetooth's default, so it needs no agreement with the other side. */
    static final int PACKET = 20;
    static final long NO_ANSWER_MS = 500;
    private static final int BUSY = 201; // BluetoothStatusCodes.ERROR_GATT_WRITE_REQUEST_BUSY

    private static final ArrayDeque<String> LOG = new ArrayDeque<>();
    private static BleMidiSender current;

    private final ArrayDeque<byte[]> queue = new ArrayDeque<>();
    private BluetoothGatt gatt;
    private BluetoothGattCharacteristic midi;
    private int writeType;
    private byte[] underWay;
    private long since;
    private int sent, problems;

    private BleMidiSender() { }

    // ---- called from Unity

    /** Opens a connection to the device that the plugin knows by this id. */
    public static synchronized void open(Object plugin, String deviceId, Context context) {
        close();
        try {
            Object output = BleMidiPackets.find(plugin, deviceId);
            BluetoothGatt theirs = output == null ? null : (BluetoothGatt) BleMidiPackets.fieldOf(output, BluetoothGatt.class);
            if (theirs == null) { log("no Bluetooth connection to copy"); return; }
            tryTheirs(theirs, (BluetoothGattCharacteristic) BleMidiPackets.fieldOf(output, BluetoothGattCharacteristic.class));
            BleMidiSender s = new BleMidiSender();
            current = s;
            s.gatt = theirs.getDevice().connectGatt(context, false, s.callback, BluetoothDevice.TRANSPORT_LE);
            log("connecting");
        } catch (Throwable t) {
            log("could not connect: " + t);
        }
    }

    public static synchronized void close() {
        BleMidiSender s = current;
        current = null;
        if (s == null || s.gatt == null) return;
        try { s.gatt.disconnect(); s.gatt.close(); } catch (Throwable ignored) { }
    }

    public static synchronized boolean ready() {
        return current != null && current.midi != null;
    }

    /** One whole MIDI message. False if there is no connection to send it on. */
    public static synchronized boolean send(byte[] message) {
        if (!ready()) return false;
        current.queue.addAll(pack(message, PACKET, System.currentTimeMillis()));
        current.pump();
        return true;
    }

    /** Call every frame: notices writes that never get an answer. Returns the next line for the log, or "". */
    public static synchronized String poll() {
        if (current != null) current.watch(System.currentTimeMillis());
        String line = LOG.poll();
        return line == null ? "" : line;
    }

    // ----

    private static void log(String line) {
        if (LOG.size() < 50) LOG.add(line);
    }

    /** One harmless byte (active sensing) the plugin's way, to learn what Android says to it. */
    private static void tryTheirs(BluetoothGatt gatt, BluetoothGattCharacteristic c) {
        if (c == null) return;
        String answer;
        try { answer = name(write(gatt, c, new byte[] { (byte) 0x80, (byte) 0x80, (byte) 0xFE }, BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE)); }
        catch (Throwable t) { answer = t.toString(); }
        log("the plugin's own connection answers: " + answer);
    }

    private static int write(BluetoothGatt gatt, BluetoothGattCharacteristic c, byte[] data, int type) {
        if (Build.VERSION.SDK_INT >= 33) return gatt.writeCharacteristic(c, data, type);
        c.setWriteType(type);
        c.setValue(data);
        return gatt.writeCharacteristic(c) ? 0 : -1;
    }

    private static String name(int code) {
        return code == 0 ? "ok" : code == BUSY ? "busy (201)" : "error " + code;
    }

    private synchronized void pump() {
        if (underWay != null || midi == null) return;
        byte[] next = queue.peek();
        if (next == null) return;
        int code;
        try { code = write(gatt, midi, next, writeType); }
        catch (Throwable t) { queue.clear(); problem("sending failed: " + t); return; }
        if (code == BUSY) { since = since == 0 ? System.currentTimeMillis() : since; return; } // watch() tries again
        queue.poll();
        if (code != 0) { problem("sending failed: " + name(code)); return; }
        underWay = next;
        since = System.currentTimeMillis();
    }

    private void watch(long now) {
        if (midi == null) return;
        if (underWay != null && now - since > NO_ANSWER_MS) {
            problem("a packet got no answer from Android");
            underWay = null;
            since = 0;
        } else if (underWay == null && !queue.isEmpty() && since != 0 && now - since > 2000) {
            problem("busy for 2 seconds, giving up on " + queue.size() + " packets");
            queue.clear();
            since = 0;
        }
        pump();
    }

    private void problem(String what) {
        if (++problems <= 10) log(what);
    }

    private synchronized void answered(int status) {
        underWay = null;
        since = 0;
        if (status != BluetoothGatt.GATT_SUCCESS) problem("a packet was refused, status " + status);
        else if (++sent == 1) log("first packet accepted");
        pump();
    }

    private final BluetoothGattCallback callback = new BluetoothGattCallback() {
        @Override
        public void onConnectionStateChange(BluetoothGatt g, int status, int state) {
            synchronized (BleMidiSender.class) {
                if (current != BleMidiSender.this) return;
                if (state == 2) { // connected
                    log("connected, looking for MIDI");
                    if (!g.discoverServices()) log("Android refused to look for MIDI");
                } else if (state == 0) {
                    midi = null;
                    log("disconnected, status " + status);
                }
            }
        }

        @Override
        public void onServicesDiscovered(BluetoothGatt g, int status) {
            synchronized (BleMidiSender.class) {
                if (current != BleMidiSender.this || midi != null) return;
                BluetoothGattService service = g.getService(SERVICE);
                BluetoothGattCharacteristic c = service == null ? null : service.getCharacteristic(MIDI);
                if (c == null) { log("no MIDI on this device, status " + status); return; }
                int can = c.getProperties();
                boolean quick = (can & BluetoothGattCharacteristic.PROPERTY_WRITE_NO_RESPONSE) != 0;
                writeType = quick ? BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE : BluetoothGattCharacteristic.WRITE_TYPE_DEFAULT;
                midi = c;
                g.requestConnectionPriority(BluetoothGatt.CONNECTION_PRIORITY_HIGH);
                log("ready (properties " + can + (quick ? ", no confirmation" : ", confirmed writes") + ")");
            }
        }

        @Override
        public void onCharacteristicWrite(BluetoothGatt g, BluetoothGattCharacteristic c, int status) {
            synchronized (BleMidiSender.class) {
                if (current == BleMidiSender.this) answered(status);
            }
        }
    };

    /**
     * Bluetooth MIDI packets for one message. Each starts with the high part of a time stamp. The low
     * part comes before the first byte and before the F7 that ends a sysex, never inside its data.
     */
    static List<byte[]> pack(byte[] m, int size, long time) {
        List<byte[]> packets = new ArrayList<>();
        byte high = (byte) (0x80 | (time >> 7 & 0x3F)), low = (byte) (0x80 | (time & 0x7F));
        boolean sysex = m.length > 1 && m[0] == (byte) 0xF0 && m[m.length - 1] == (byte) 0xF7;
        byte[] p = new byte[size];
        int n = 0;
        p[n++] = high;
        p[n++] = low;
        for (int i = 0; i < m.length; i++) {
            boolean end = sysex && i == m.length - 1;
            if (n + (end ? 2 : 1) > size) { // the last F7 keeps its time stamp with it
                packets.add(java.util.Arrays.copyOf(p, n));
                n = 0;
                p[n++] = high;
            }
            if (end) p[n++] = low;
            p[n++] = m[i];
        }
        packets.add(java.util.Arrays.copyOf(p, n));
        return packets;
    }
}
