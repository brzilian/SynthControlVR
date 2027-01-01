package net.olivetreedesign.synthcontrol;

import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothGatt;
import android.bluetooth.BluetoothGattCallback;
import android.bluetooth.BluetoothGattCharacteristic;
import android.bluetooth.BluetoothGattDescriptor;
import android.bluetooth.BluetoothGattService;
import android.content.Context;
import android.os.Build;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

/**
 * Sends and receives Bluetooth MIDI over a connection of its own. The MIDI plugin still finds the
 * device, but on the Quest 3 nothing it sends comes out, and it hides why. This keeps one
 * write under way at a time, waits for Android's answer, and puts every problem in a log.
 *
 * Before the first message it reads the MIDI channel and then switches notifications on, one after the
 * other, as the Bluetooth MIDI rules ask. The plugin asks for both at once, so Android refuses its read.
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
    private final ArrayDeque<byte[]> received = new ArrayDeque<>();
    private BluetoothGatt gatt;
    private BluetoothGattCharacteristic midi;
    private int writeType;
    private byte[] underWay;
    private long since;
    private int sent, problems, reconnects;
    private BluetoothGattCharacteristic found; // the MIDI channel, before it is ready for use
    private int step; // what we wait for: one of the STEP values
    private boolean asked, pairing, down, byAddress, wasReady;
    private long stepSince, pairingSince, readySince;
    private static final int STEP_NONE = 0, STEP_READ = 1, STEP_NOTIFY = 2;
    private static final UUID NOTIFY = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb");

    private BleMidiSender() { }

    // ---- called from Unity

    /** Opens a connection to the device that the plugin knows by this id. */
    public static synchronized void open(Object plugin, String deviceId, Context context) {
        close();
        try {
            Object output = BleMidiPackets.find(plugin, deviceId);
            BluetoothGatt theirs = output == null ? null : (BluetoothGatt) BleMidiPackets.fieldOf(output, BluetoothGatt.class);
            if (theirs == null) { log("no Bluetooth connection to copy"); return; }
            BleMidiSender s = new BleMidiSender();
            current = s;
            s.gatt = theirs.getDevice().connectGatt(context, false, s.callback, BluetoothDevice.TRANSPORT_LE);
            log("connecting");
        } catch (Throwable t) {
            log("could not connect: " + t);
        }
    }

    /**
     * Connects to a device that was used before, without the plugin. Android doesn't say which of two kinds an
     * address is, and only the right one connects, so the caller alternates.
     */
    public static synchronized void openAddress(String address, boolean random, Context context) {
        close();
        try {
            BluetoothAdapter adapter = BluetoothAdapter.getDefaultAdapter();
            if (adapter == null || !adapter.isEnabled()) { log("Bluetooth is off"); return; }
            BluetoothDevice d = Build.VERSION.SDK_INT >= 33
                ? adapter.getRemoteLeDevice(address, random ? BluetoothDevice.ADDRESS_TYPE_RANDOM : BluetoothDevice.ADDRESS_TYPE_PUBLIC)
                : adapter.getRemoteDevice(address);
            BleMidiSender s = new BleMidiSender();
            s.byAddress = true;
            s.gatt = d.connectGatt(context, false, s.callback, BluetoothDevice.TRANSPORT_LE);
            if (s.gatt != null) current = s;
        } catch (Throwable t) {
            log("could not connect by address: " + t);
        }
    }

    /** The address of the device that is ready, or "". */
    public static synchronized String address() {
        try { return ready() ? current.gatt.getDevice().getAddress() : ""; } catch (Throwable t) { return ""; }
    }

    /** No connection, and none on its way. */
    public static synchronized boolean idle() {
        return current == null || current.down;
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

    /** One whole MIDI message. Waits in line while connecting. False if there is no connection to send it on. */
    public static synchronized boolean send(byte[] message) {
        if (current == null || current.down) return false;
        if (current.queue.size() > 200) { current.problem("too much waiting to be sent, a message was dropped"); return true; }
        current.queue.addAll(pack(message, PACKET, System.currentTimeMillis()));
        current.pump();
        return true;
    }

    /** Pairs with the device, for one that ignores messages from strangers. False if there is nothing to do. */
    public static synchronized boolean pair() {
        BleMidiSender s = current;
        if (s == null || s.down || s.pairing || s.gatt == null) return false;
        try {
            BluetoothDevice d = s.gatt.getDevice();
            if (d.getBondState() == BluetoothDevice.BOND_BONDED) { log("already paired"); return false; }
            if (!d.createBond()) { log("Android refused to pair"); return false; }
        } catch (Throwable t) { log("could not pair: " + t); return false; }
        s.pairing = true;
        s.pairingSince = System.currentTimeMillis();
        log("pairing");
        return true;
    }

    /** Everything that came in since the last call, as whole packets, each after its length in two bytes. */
    public static synchronized byte[] receive() {
        if (current == null || current.received.isEmpty()) return new byte[0];
        java.io.ByteArrayOutputStream all = new java.io.ByteArrayOutputStream();
        for (byte[] p; (p = current.received.poll()) != null; ) {
            all.write(p.length >> 8);
            all.write(p.length);
            all.write(p, 0, p.length);
        }
        return all.toByteArray();
    }

    private void keep(byte[] packet) {
        synchronized (BleMidiSender.class) {
            if (current != this || packet == null || packet.length == 0) return;
            if (received.size() > 4000) { received.clear(); problem("too much waiting to be read, packets were dropped"); }
            received.add(packet.clone());
        }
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

    private void next(int what) {
        step = what;
        asked = false;
        stepSince = System.currentTimeMillis();
        advance(stepSince);
    }

    // Reads the MIDI channel, then switches notifications on, then lets messages out. Android takes one
    // request at a time and the plugin makes its own, so a refused request is tried again.
    private void advance(long now) {
        if (step == STEP_NONE) return;
        try {
            if (step == STEP_READ) {
                if (!asked) asked = gatt.readCharacteristic(found);
            } else if (!asked) {
                if (!gatt.setCharacteristicNotification(found, true)) log("Android refused to pass on what comes in");
                BluetoothGattDescriptor d = found.getDescriptor(NOTIFY);
                if (d == null) { log("no notifications on this device"); begin(); return; }
                if (Build.VERSION.SDK_INT >= 33) asked = gatt.writeDescriptor(d, BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE) == 0;
                else { d.setValue(BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE); asked = gatt.writeDescriptor(d); }
            }
        } catch (Throwable t) { log("getting ready failed: " + t); asked = true; }
        // Android may be pairing because of the read, and that can wait for the person.
        long patience = bond() == BluetoothDevice.BOND_BONDING ? 30000 : 3000;
        if (now - stepSince <= patience) return;
        log((step == STEP_READ ? "the first read" : "switching notifications on") + (asked ? " got no answer" : " was refused"));
        if (step == STEP_READ) next(STEP_NOTIFY); else begin();
    }

    private void begin() {
        step = STEP_NONE;
        midi = found;
        wasReady = true;
        readySince = System.currentTimeMillis();
        int can = midi.getProperties();
        log("ready (properties " + can + (writeType == BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE ? ", no confirmation, " : ", confirmed writes, ")
            + (bond() == BluetoothDevice.BOND_BONDED ? "paired)" : "not paired)"));
        pump();
    }

    private int bond() {
        try { return gatt.getDevice().getBondState(); } catch (Throwable t) { return BluetoothDevice.BOND_NONE; }
    }

    private void watchPairing(long now) {
        int bond = bond();
        if (bond == BluetoothDevice.BOND_BONDED) {
            pairing = false;
            log("paired");
            if (found != null && !down) { midi = null; underWay = null; next(STEP_READ); }
        } else if (now - pairingSince > (bond == BluetoothDevice.BOND_BONDING ? 60000 : 3000)) {
            pairing = false;
            log("pairing failed");
        }
    }

    private void watch(long now) {
        if (pairing) watchPairing(now);
        advance(now);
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
                    found = null;
                    underWay = null;
                    queue.clear();
                    step = STEP_NONE;
                    if (byAddress && !wasReady) { down = true; return; } // the caller tries again
                    log("disconnected, status " + status);
                    if (readySince != 0 && System.currentTimeMillis() - readySince > 20000) reconnects = 0; // it did work
                    readySince = 0;
                    down = ++reconnects > 3 || !g.connect(); // pairing can end a connection
                    log(down ? "gave up on this connection" : "connecting again");
                }
            }
        }

        @Override
        public void onServicesDiscovered(BluetoothGatt g, int status) {
            synchronized (BleMidiSender.class) {
                if (current != BleMidiSender.this || found != null) return;
                BluetoothGattService service = g.getService(SERVICE);
                BluetoothGattCharacteristic c = service == null ? null : service.getCharacteristic(MIDI);
                if (c == null) { log("no MIDI on this device, status " + status); return; }
                int can = c.getProperties();
                boolean quick = (can & BluetoothGattCharacteristic.PROPERTY_WRITE_NO_RESPONSE) != 0;
                writeType = quick ? BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE : BluetoothGattCharacteristic.WRITE_TYPE_DEFAULT;
                found = c;
                g.requestConnectionPriority(BluetoothGatt.CONNECTION_PRIORITY_HIGH);
                next(STEP_READ);
            }
        }

        @Override
        @SuppressWarnings("deprecation") // the newer form calls this one
        public void onCharacteristicRead(BluetoothGatt g, BluetoothGattCharacteristic c, int status) {
            synchronized (BleMidiSender.class) {
                if (current != BleMidiSender.this || step != STEP_READ) return;
                log(status == 0 ? "first read ok" : "first read refused, status " + status);
                next(STEP_NOTIFY);
            }
        }

        @Override
        public void onCharacteristicChanged(BluetoothGatt g, BluetoothGattCharacteristic c, byte[] value) {
            keep(value); // Android 13 and later
        }

        @Override
        @SuppressWarnings("deprecation")
        public void onCharacteristicChanged(BluetoothGatt g, BluetoothGattCharacteristic c) {
            if (Build.VERSION.SDK_INT < 33) keep(c.getValue());
        }

        @Override
        public void onDescriptorWrite(BluetoothGatt g, BluetoothGattDescriptor d, int status) {
            synchronized (BleMidiSender.class) {
                if (current != BleMidiSender.this || step != STEP_NOTIFY) return;
                if (status != 0) log("notifications refused, status " + status);
                begin();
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
