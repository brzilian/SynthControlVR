package net.olivetreedesign.synthcontrol;

import java.lang.reflect.Field;
import java.lang.reflect.Modifier;
import java.util.Map;

/**
 * Keeps outgoing Bluetooth MIDI packets small enough for every device.
 *
 * On a Quest 3 the MIDI plugin's library (ble-midi 0.0.21) assumes packets of 514 bytes without
 * agreeing on that size with the other side. If the real limit is Bluetooth's default of 20, longer
 * messages are lost on the way out, while everything coming in still works. The size isn't open to
 * change, and the names inside the library are shortened, so this finds the number by what it holds.
 */
public final class BleMidiPackets {
    private BleMidiPackets() { }

    /** @return what happened, for the log. Starts with "ok" when the size is now what was asked for. */
    public static String limit(Object plugin, String deviceId, int size) {
        try {
            Object device = find(plugin, deviceId);
            if (device == null) return "not a Bluetooth output";
            int before = sizeOf(device);
            device.getClass().getMethod("start").invoke(device); // harmless if it runs already
            if (before == size) return "ok, already " + size;
            Field only = null;
            for (Field f : device.getClass().getDeclaredFields()) {
                if (f.getType() != int.class || Modifier.isStatic(f.getModifiers())) continue;
                f.setAccessible(true);
                if (f.getInt(device) != before) continue;
                if (only != null) return "two numbers could be the size " + before;
                only = f;
            }
            if (only == null) return "size " + before + " not found";
            only.setInt(device, size);
            if (sizeOf(device) != size) {
                only.setInt(device, before);
                return "size " + before + " didn't change";
            }
            return "ok, " + before + " to " + size;
        } catch (Throwable t) {
            return "failed: " + t;
        }
    }

    private static int sizeOf(Object device) throws Exception {
        return (Integer) device.getClass().getMethod("getBufferSize").invoke(device);
    }

    /** The value of the first field of this type, whatever its name. */
    static Object fieldOf(Object owner, Class<?> type) throws Exception {
        for (Field f : owner.getClass().getDeclaredFields()) {
            if (f.getType() != type) continue;
            f.setAccessible(true);
            return f.get(owner);
        }
        return null;
    }

    static Object find(Object plugin, String deviceId) throws Exception {
        for (Field f : plugin.getClass().getDeclaredFields()) {
            if (!Map.class.isAssignableFrom(f.getType())) continue;
            f.setAccessible(true);
            Map<?, ?> map = (Map<?, ?>) f.get(plugin);
            Object value = map == null ? null : map.get(deviceId);
            if (value == null) continue;
            for (Class<?> c = value.getClass(); c != null; c = c.getSuperclass())
                if (c.getName().endsWith("MidiOutputDevice")) return value;
        }
        return null;
    }
}
