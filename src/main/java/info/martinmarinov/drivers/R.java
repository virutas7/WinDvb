package info.martinmarinov.drivers;

import java.util.HashMap;
import java.util.Map;

public final class R {
    public static final class string {
        public static final int app_name = 1;
        public static final int no_devices_found = 2;
        public static final int cannot_open_usb_connection = 3;
        public static final int unexpected_usb_endpoint = 4;
        public static final int cannot_claim_usb_interface = 5;
        public static final int cannot_send_control_message = 6;
        public static final int cannot_send_control_message_checksum = 7;
        public static final int failed_to_write_to_register = 8;
        public static final int failed_to_read_from_register = 9;
        public static final int timed_out_read_from_register = 10;
        public static final int cannot_turn_on = 11;
        public static final int unrecognized_tuner_on_device = 12;
        public static final int unsupported_tuner_on_device = 13;
        public static final int unsuported_i2c_operation = 14;
        public static final int i2c_communication_failure = 15;
        public static final int cannot_calibrate_tuner = 16;
        public static final int failed_callibration_step = 17;
        public static final int cannot_tune = 18;
        public static final int invalid_bw = 19;
        public static final int cannot_read_snr = 20;
        public static final int unsuported_platform = 21;
        public static final int rec_name = 22;
        public static final int bad_api_usage = 23;
        public static final int unexpected_chip_id = 24;
        public static final int usupported_clock_speed = 25;
        public static final int unsupported_slave_on_tuner = 26;
        public static final int cannot_load_firmware = 27;
        public static final int unsupported_delivery_system = 28;
    }

    public static final class raw {
        public static final int dvbdemodsi2168a2001fw = 101;
        public static final int dvbdemodsi2168a3001fw = 102;
        public static final int dvbdemodsi2168b4001fw = 103;
        public static final int dvbdemodsi2168d6001fw = 104;
        public static final int dvbtunersi2141a1001fw = 105;
        public static final int dvbtunersi2158a2001fw = 106;
        public static final int dvbusbaf903502fw = 107;
        public static final int dvbusbit913501fw = 108;
        public static final int dvbusbit913502fw = 109;
        public static final int dvbusbit930301fw = 110;
        public static final int mn8847202fw = 111;
        public static final int mn8847301fw = 112;
    }

    private static final Map<Integer, String> STRINGS = new HashMap<>();
    private static final Map<Integer, String> RAWS = new HashMap<>();

    static {
        STRINGS.put(string.app_name, "WinDvb");
        STRINGS.put(string.no_devices_found, "No devices found");
        STRINGS.put(string.cannot_open_usb_connection, "Cannot open USB device connection");
        STRINGS.put(string.unexpected_usb_endpoint, "Unexpected USB endpoint");
        STRINGS.put(string.cannot_claim_usb_interface, "Cannot claim USB interface");
        STRINGS.put(string.cannot_send_control_message, "Cannot send USB control message. Error code %d");
        STRINGS.put(string.cannot_send_control_message_checksum, "Cannot send USB control message. Checksum failed.");
        STRINGS.put(string.failed_to_write_to_register, "Failed to write to register");
        STRINGS.put(string.failed_to_read_from_register, "Failed to read from register");
        STRINGS.put(string.timed_out_read_from_register, "Timed out reading from register");
        STRINGS.put(string.cannot_turn_on, "Cannot turn on device");
        STRINGS.put(string.unrecognized_tuner_on_device, "Unrecognized tuner on USB device");
        STRINGS.put(string.unsupported_tuner_on_device, "The tuner chip of this DVB-T dongle is unsupported.");
        STRINGS.put(string.unsuported_i2c_operation, "Unsupported i2c operation");
        STRINGS.put(string.i2c_communication_failure, "I2C communication with tuner failed");
        STRINGS.put(string.cannot_calibrate_tuner, "Cannot calibrate tuner");
        STRINGS.put(string.failed_callibration_step, "A tuner calibration step has failed");
        STRINGS.put(string.cannot_tune, "Cannot tune to %1$d MHz");
        STRINGS.put(string.invalid_bw, "Invalid bandwidth");
        STRINGS.put(string.cannot_read_snr, "Cannot read SNR");
        STRINGS.put(string.unsuported_platform, "Platform not supported.");
        STRINGS.put(string.rec_name, "TS rec at %1$.2f MHz bw %2$.2f MHz");
        STRINGS.put(string.bad_api_usage, "Bad API usage. Internal bug.");
        STRINGS.put(string.unexpected_chip_id, "Unexpected chip id");
        STRINGS.put(string.usupported_clock_speed, "Chip has unsupported clock speed");
        STRINGS.put(string.unsupported_slave_on_tuner, "Unsupported slave demodulator on tuner");
        STRINGS.put(string.cannot_load_firmware, "Cannot load device firmware");
        STRINGS.put(string.unsupported_delivery_system, "The hardware does not support the selected delivery system");

        RAWS.put(raw.dvbdemodsi2168a2001fw, "dvbdemodsi2168a2001fw");
        RAWS.put(raw.dvbdemodsi2168a3001fw, "dvbdemodsi2168a3001fw");
        RAWS.put(raw.dvbdemodsi2168b4001fw, "dvbdemodsi2168b4001fw");
        RAWS.put(raw.dvbdemodsi2168d6001fw, "dvbdemodsi2168d6001fw");
        RAWS.put(raw.dvbtunersi2141a1001fw, "dvbtunersi2141a1001fw");
        RAWS.put(raw.dvbtunersi2158a2001fw, "dvbtunersi2158a2001fw");
        RAWS.put(raw.dvbusbaf903502fw, "dvbusbaf903502fw");
        RAWS.put(raw.dvbusbit913501fw, "dvbusbit913501fw");
        RAWS.put(raw.dvbusbit913502fw, "dvbusbit913502fw");
        RAWS.put(raw.dvbusbit930301fw, "dvbusbit930301fw");
        RAWS.put(raw.mn8847202fw, "mn8847202fw");
        RAWS.put(raw.mn8847301fw, "mn8847301fw");
    }

    public static String getString(int id) {
        return STRINGS.getOrDefault(id, "Unknown string #" + id);
    }

    public static String getRawName(int id) {
        String n = RAWS.get(id);
        if (n == null) throw new IllegalArgumentException("Unknown raw id: " + id);
        return n;
    }
}
