package android.os;

import java.io.FilterInputStream;
import java.io.FilterOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.PipedInputStream;
import java.io.PipedOutputStream;

public class ParcelFileDescriptor {
    private final InputStream in;
    private final OutputStream out;

    private ParcelFileDescriptor(InputStream in, OutputStream out) {
        this.in = in;
        this.out = out;
    }

    public static ParcelFileDescriptor[] createPipe() throws IOException {
        PipedInputStream pis = new PipedInputStream(1024 * 1024); // 1 MB ring buffer for smooth TS
        PipedOutputStream pos = new PipedOutputStream(pis);
        return new ParcelFileDescriptor[]{
                new ParcelFileDescriptor(pis, null),
                new ParcelFileDescriptor(null, pos)
        };
    }

    public static class AutoCloseInputStream extends FilterInputStream {
        public AutoCloseInputStream(ParcelFileDescriptor pfd) {
            super(pfd.in);
        }
    }

    public static class AutoCloseOutputStream extends FilterOutputStream {
        public AutoCloseOutputStream(ParcelFileDescriptor pfd) {
            super(pfd.out);
        }

        @Override
        public void write(byte[] b, int off, int len) throws IOException {
            out.write(b, off, len);
        }
    }
}
