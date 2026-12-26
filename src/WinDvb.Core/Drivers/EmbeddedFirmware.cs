using System.Reflection;

namespace WinDvb.Core.Drivers;

internal static class EmbeddedFirmware
{
    public static byte[] Load(string fileName)
    {
        var asm = typeof(EmbeddedFirmware).Assembly;
        string target = $"WinDvb.Core.Firmwares.{fileName}";
        using Stream? s = asm.GetManifestResourceStream(target);
        if (s == null)
            throw new FileNotFoundException($"Embedded firmware resource not found: {target}");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static byte[]? TryLoad(string fileName)
    {
        var asm = typeof(EmbeddedFirmware).Assembly;
        string target = $"WinDvb.Core.Firmwares.{fileName}";
        using Stream? s = asm.GetManifestResourceStream(target);
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
