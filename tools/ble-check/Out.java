package net.olivetreedesign.synthcontrol;
/** Like the plugin's Bluetooth output: its fields are only known by type. */
class Out extends Check.MidiOutputDevice { final android.bluetooth.BluetoothGatt f; final android.bluetooth.BluetoothGattCharacteristic g = new android.bluetooth.BluetoothGattCharacteristic(); Out(android.bluetooth.BluetoothGatt b) { f = b; } }
