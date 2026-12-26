namespace WinDvb.Core.Drivers;

public enum DeliverySystem
{
    DVBT,
    DVBT2,
    DVBC
}

public sealed class DvbTelemetry
{
    public bool PllLocked { get; set; }
    public int FsmStage { get; set; }
    public bool HasSignal { get; set; }
    public bool HasCarrier { get; set; }
    public bool HasViterbi { get; set; }
    public bool HasSync { get; set; }
    public bool HasLock { get; set; }
    public double SnrDb { get; set; }
    public int RfStrengthPct { get; set; }
    public int Ber { get; set; }
    public int DagcVal { get; set; }
    public int IfAgcVal { get; set; }
    public string Constellation { get; set; } = "—";
    public string FftMode { get; set; } = "—";
    public string GuardInterval { get; set; } = "—";
    public string CodeRate { get; set; } = "—";
}

public interface IDvbDevice : IDisposable
{
    string DeviceName { get; }
    string DebugInfo { get; }
    bool IsRtlSdrBlogV4 { get; }
    bool IsExperimental { get; }
    bool BiasTeeSafelyOff { get; }
    DeliverySystem[] SupportedSystems { get; }

    void Open();
    void Tune(long frequencyHz, int bandwidthHz, DeliverySystem system);
    void SetBlogV4Options(int vgaCode, bool notchEnabled);
    DvbTelemetry ReadTelemetry();
    int ReadTsBulk(byte[] buffer, int length, out int win32Error);
    void ResetTsPipe();
    void AbortTsPipe() { }
}
