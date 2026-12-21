using System.Runtime.InteropServices;

namespace RitabInspection.Core.Hardware;

/// <summary>
/// x64 P/Invoke declarations for KEYENCE LJ-S8000 native library (LJS8_IF.dll).
/// Place LJS8_IF.dll (and its KEYENCE SDK dependencies) next to RitabInspection.Web.exe
/// or in the system PATH before switching Sensor:Mode to "DirectLan".
/// </summary>
public static class KeyenceLjsNativeMethods
{
    public const string DllName = "LJS8_IF.dll";

    public const int RcOk = 0x0000;
    public const int RcErrOpenDevice = 0x1001;
    public const int RcErrNotOpen = 0x1002;
    public const int RcErrTimeout = 0x1005;

    [StructLayout(LayoutKind.Sequential)]
    public struct EthernetConfig
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] IpAddress;
        public ushort CommandPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
        public byte[] Reserved;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int LJS8IF_Initialize();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int LJS8IF_Finalize();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int LJS8IF_EthernetOpen(int deviceId, ref EthernetConfig ethernetConfig);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int LJS8IF_CommunicationClose(int deviceId);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int LJS8IF_Trigger(int deviceId);

    public static bool IsNativeDllAvailable()
    {
        if (NativeLibrary.TryLoad(DllName, out var handle))
        {
            NativeLibrary.Free(handle);
            return true;
        }

        return false;
    }
}
