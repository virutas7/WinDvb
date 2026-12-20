package android.content.res;

import info.martinmarinov.drivers.R;

import java.io.InputStream;

public class Resources {
    public String getString(int id) {
        return R.getString(id);
    }

    public String getString(int id, Object... formatArgs) {
        return String.format(R.getString(id), formatArgs);
    }

    public InputStream openRawResource(int id) {
        String name = R.getRawName(id);
        InputStream is = Resources.class.getResourceAsStream("/raw/" + name);
        if (is == null) {
            throw new IllegalStateException("Missing raw firmware resource: /raw/" + name);
        }
        return is;
    }
}
