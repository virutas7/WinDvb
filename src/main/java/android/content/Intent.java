package android.content;

public class Intent {
    private final String action;
    public Intent(String action) { this.action = action; }
    public String getAction() { return action; }
    public <T> T getParcelableExtra(String name) { return null; }
    public boolean getBooleanExtra(String name, boolean defaultValue) { return defaultValue; }
}
