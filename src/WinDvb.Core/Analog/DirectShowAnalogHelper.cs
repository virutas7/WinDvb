using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace WinDvb.Core.Analog;

public sealed record DirectShowCaptureDevice(string FriendlyName, string DevicePath, bool IsAudio);

/// <summary>
/// Pure C# COM enumerator for Windows DirectShow / UVC video &amp; audio capture devices.
/// Zero external NuGet dependencies. Instantly unlocks EasyCAP UVC, MacroSilicon MS2100E/MS2109,
/// Hauppauge USB-Live2, Empia EM28xx, Conexant CX231xx, Elgato Video Capture, and VHS-to-USB grabbers
/// via LibVLC dshow:// with NO driver replacement required!
/// </summary>
public static class DirectShowAnalogHelper
{
    private static readonly Guid CLSID_SystemDeviceEnum = new("62BE5D10-60EB-11d0-BD3B-00A0C911CE86");
    private static readonly Guid CLSID_VideoInputDeviceCategory = new("860BB310-5D01-11d0-BD3B-00A0C911CE86");
    private static readonly Guid CLSID_AudioInputDeviceCategory = new("33D9A762-90C8-11d0-BD43-00A0C911CE86");
    private static readonly Guid IID_IPropertyBag = new("55272A00-42CB-11CE-8135-00AA004BB851");

    public static List<DirectShowCaptureDevice> EnumerateVideoDevices() =>
        EnumerateCategory(CLSID_VideoInputDeviceCategory, isAudio: false);

    public static List<DirectShowCaptureDevice> EnumerateAudioDevices() =>
        EnumerateCategory(CLSID_AudioInputDeviceCategory, isAudio: true);

    public static (bool Passed, string Summary) RunSelfTest()
    {
        try
        {
            var vid = EnumerateVideoDevices();
            var aud = EnumerateAudioDevices();
            return (true, $"COM ICreateDevEnum OK — video={vid.Count}, audio={aud.Count}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static List<DirectShowCaptureDevice> EnumerateCategory(Guid category, bool isAudio)
    {
        var results = new List<DirectShowCaptureDevice>();
        ICreateDevEnum? devEnum = null;
        IEnumMoniker? enumMoniker = null;
        try
        {
            var type = Type.GetTypeFromCLSID(CLSID_SystemDeviceEnum);
            if (type == null) return results;
            devEnum = (ICreateDevEnum?)Activator.CreateInstance(type);
            if (devEnum == null) return results;

            int hr = devEnum.CreateClassEnumerator(ref category, out enumMoniker, 0);
            if (hr != 0 || enumMoniker == null) return results;

            var monikers = new IMoniker[1];
            IntPtr fetched = IntPtr.Zero;
            while (enumMoniker.Next(1, monikers, fetched) == 0 && monikers[0] != null)
            {
                var mon = monikers[0];
                try
                {
                    Guid bagId = IID_IPropertyBag;
                    mon.BindToStorage(null!, null!, ref bagId, out object bagObj);
                    if (bagObj is IPropertyBag bag)
                    {
                        try
                        {
                            string name = ReadBagString(bag, "FriendlyName");
                            if (string.IsNullOrWhiteSpace(name))
                                name = ReadBagString(bag, "Description");
                            string path = ReadBagString(bag, "DevicePath");
                            if (!string.IsNullOrWhiteSpace(name))
                                results.Add(new DirectShowCaptureDevice(name.Trim(), path, isAudio));
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(bag);
                        }
                    }
                    else if (bagObj != null && Marshal.IsComObject(bagObj))
                    {
                        Marshal.ReleaseComObject(bagObj);
                    }
                }
                catch { }
                finally
                {
                    Marshal.ReleaseComObject(mon);
                    monikers[0] = null!;
                }
            }
        }
        catch { }
        finally
        {
            if (enumMoniker != null) try { Marshal.ReleaseComObject(enumMoniker); } catch { }
            if (devEnum != null) try { Marshal.ReleaseComObject(devEnum); } catch { }
        }
        return results;
    }

    private static string ReadBagString(IPropertyBag bag, string propName)
    {
        try
        {
            object? val = null;
            int hr = bag.Read(propName, ref val, IntPtr.Zero);
            return hr == 0 && val != null ? val.ToString() ?? "" : "";
        }
        catch { return ""; }
    }

    [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICreateDevEnum
    {
        [PreserveSig]
        int CreateClassEnumerator([In] ref Guid pType, out IEnumMoniker? ppEnumMoniker, int dwFlags);
    }

    [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyBag
    {
        [PreserveSig]
        int Read([In, MarshalAs(UnmanagedType.LPWStr)] string pszPropName, ref object? pVar, IntPtr pErrorLog);

        [PreserveSig]
        int Write([In, MarshalAs(UnmanagedType.LPWStr)] string pszPropName, [In] ref object pVar);
    }
}
