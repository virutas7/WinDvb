package info.martinmarinov.usbxfer;

import java.io.IOException;

public interface ByteSink {
    void consume(byte[] data, int length) throws IOException;
}
