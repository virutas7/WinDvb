package android.util;

public final class Log {
    public static volatile boolean verbose = false;

    public static int d(String tag, String msg) {
        if (verbose) System.out.println("[D/" + tag + "] " + msg);
        return 0;
    }

    public static int i(String tag, String msg) {
        System.out.println("[I/" + tag + "] " + msg);
        return 0;
    }

    public static int w(String tag, String msg) {
        System.err.println("[W/" + tag + "] " + msg);
        return 0;
    }

    public static int w(String tag, String msg, Throwable tr) {
        System.err.println("[W/" + tag + "] " + msg + ": " + tr);
        return 0;
    }

    public static int e(String tag, String msg) {
        System.err.println("[E/" + tag + "] " + msg);
        return 0;
    }

    public static int e(String tag, String msg, Throwable tr) {
        System.err.println("[E/" + tag + "] " + msg + ": " + tr);
        return 0;
    }

    public static int v(String tag, String msg) {
        return 0;
    }
}
