package info.martinmarinov.usbxfer;

import java.io.Closeable;
import java.io.IOException;

public interface ByteSource extends Closeable {
    void open() throws IOException;
    void readNext(ByteSink sink) throws IOException, InterruptedException;
}
