using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GlassLink.Core.Vdd;

public enum VddDeviceStatus
{
    Ok = 0,
    Inaccessible,
    Unknown,
    UnknownProblem,
    Disabled,
    DriverError,
    RestartRequired,
    DisabledService,
    NotInstalled
}

public static class ParsecVdd
{
    public const string DisplayId = "PSCCDD0";
    public const string DisplayName = "ParsecVDA";
    public const string AdapterName = "Parsec Virtual Display Adapter";
    public const string HardwareId = @"Root\Parsec\VDA";

    private const uint IoctlAdd = 0x0022e004;
    private const uint IoctlRemove = 0x0022a008;
    private const uint IoctlUpdate = 0x0022a00c;
    private const uint IoctlVersion = 0x0022e010;

    public static readonly Guid AdapterGuid = new("00b41627-04c4-429e-a26e-0265cf50c8fa");
    public static readonly Guid ClassGuid = new("4d36e968-e325-11ce-bfc1-08002be10318");

    private const int DigcfPresent = 0x0002;
    private const int DigcfDeviceInterface = 0x0010;

    public static VddDeviceStatus QueryStatus()
    {
        var classGuid = ClassGuid;
        var devInfo = SetupDiGetClassDevs(ref classGuid, null, IntPtr.Zero, DigcfPresent);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
        {
            return VddDeviceStatus.Inaccessible;
        }

        try
        {
            var data = new SpDevInfoData { cbSize = (uint)Marshal.SizeOf<SpDevInfoData>() };
            for (uint index = 0; SetupDiEnumDeviceInfo(devInfo, index, ref data); index++)
            {
                var hardwareId = GetRegistryProperty(devInfo, ref data, SpdrpHardwareId);
                if (hardwareId == null || !hardwareId.Contains(HardwareId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (CM_Get_DevNode_Status(out var status, out var problem, data.DevInst, 0) != 0)
                {
                    return VddDeviceStatus.NotInstalled;
                }

                if ((status & (DnDriverLoaded | DnStarted)) != 0)
                {
                    return VddDeviceStatus.Ok;
                }

                return problem switch
                {
                    CmProbNeedRestart => VddDeviceStatus.RestartRequired,
                    CmProbDisabled or CmProbHardwareDisabled => VddDeviceStatus.Disabled,
                    CmProbDisabledService => VddDeviceStatus.DisabledService,
                    _ => VddDeviceStatus.UnknownProblem
                };
            }

            return VddDeviceStatus.NotInstalled;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    public static SafeFileHandle? Open()
    {
        var adapterGuid = AdapterGuid;
        var devInfo = SetupDiGetClassDevs(ref adapterGuid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            var interfaceData = new SpDeviceInterfaceData { cbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>() };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref adapterGuid, index, ref interfaceData); index++)
            {
                SetupDiGetDeviceInterfaceDetail(devInfo, ref interfaceData, IntPtr.Zero, 0, out var required, IntPtr.Zero);
                if (required == 0)
                {
                    continue;
                }

                var buffer = Marshal.AllocHGlobal((int)required);
                try
                {
                    var detail = new SpDeviceInterfaceDetailData
                    {
                        cbSize = IntPtr.Size == 8 ? 8u : 6u
                    };
                    Marshal.StructureToPtr(detail, buffer, false);

                    if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref interfaceData, buffer, required, out _, IntPtr.Zero))
                    {
                        continue;
                    }

                    var path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    var handle = CreateFile(
                        path,
                        GenericRead | GenericWrite,
                        FileShareRead | FileShareWrite,
                        IntPtr.Zero,
                        OpenExisting,
                        FileAttributeNormal | FileFlagOverlapped | FileFlagNoBuffering | FileFlagWriteThrough,
                        IntPtr.Zero);

                    if (!handle.IsInvalid)
                    {
                        return handle;
                    }

                    handle.Dispose();
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        return null;
    }

    public static int Version(SafeFileHandle device) => (int)IoControl(device, IoctlVersion, null, 0);

    public static void Ping(SafeFileHandle device) => IoControl(device, IoctlUpdate, null, 0);

    public static int Add(SafeFileHandle device)
    {
        var index = (int)IoControl(device, IoctlAdd, null, 0);
        Ping(device);
        return index;
    }

    public static void Remove(SafeFileHandle device, int index)
    {
        var data = new byte[2];
        data[0] = (byte)((index >> 8) & 0xFF);
        data[1] = (byte)(index & 0xFF);
        IoControl(device, IoctlRemove, data, data.Length);
        Ping(device);
    }

    private static unsafe uint IoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize)
    {
        var inBuffer = stackalloc byte[32];
        var outBuffer = stackalloc uint[1];
        var overlapped = stackalloc NativeOverlapped[1];
        var overlappedPtr = (NativeOverlapped*)overlapped;
        overlappedPtr->EventHandle = CreateEvent(IntPtr.Zero, true, false, null);

        try
        {
            for (var i = 0; i < 32; i++)
            {
                inBuffer[i] = 0;
            }

            if (input != null && inputSize > 0)
            {
                fixed (byte* src = input)
                {
                    Buffer.MemoryCopy(src, inBuffer, 32, Math.Min(inputSize, 32));
                }
            }

            DeviceIoControl(device, code, (IntPtr)inBuffer, 32, (IntPtr)outBuffer, 4, out _, overlappedPtr);

            if (!GetOverlappedResultEx(device, overlappedPtr, out _, 5000, false))
            {
                return uint.MaxValue;
            }

            return *outBuffer;
        }
        finally
        {
            if (overlappedPtr->EventHandle != IntPtr.Zero)
            {
                CloseHandle(overlappedPtr->EventHandle);
            }
        }
    }

    private static string? GetRegistryProperty(IntPtr devInfo, ref SpDevInfoData data, uint property)
    {
        SetupDiGetDeviceRegistryProperty(devInfo, ref data, property, out _, IntPtr.Zero, 0, out var required);
        if (required == 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            if (!SetupDiGetDeviceRegistryProperty(devInfo, ref data, property, out _, buffer, required, out _))
            {
                return null;
            }

            return Marshal.PtrToStringUni(buffer)?.Replace("\0", string.Empty);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private const uint SpdrpHardwareId = 0x00000002;
    private const uint DnDriverLoaded = 0x00000001;
    private const uint DnStarted = 0x00000008;
    private const uint CmProbNeedRestart = 0x0000000E;
    private const uint CmProbDisabled = 0x00000016;
    private const uint CmProbHardwareDisabled = 0x00000018;
    private const uint CmProbDisabledService = 0x00000020;

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint FileFlagNoBuffering = 0x20000000;
    private const uint FileFlagWriteThrough = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceDetailData
    {
        public uint cbSize;
        public char DevicePath;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr devInfo, uint memberIndex, ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr devInfo, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr devInfo, ref SpDeviceInterfaceData deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint detailSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr devInfo, ref SpDevInfoData deviceInfoData, uint property, out uint propertyRegDataType, IntPtr propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devInfo);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint devInst, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, IntPtr inBuffer, uint inBufferSize, IntPtr outBuffer, uint outBufferSize, out uint bytesReturned, NativeOverlapped* overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool GetOverlappedResultEx(SafeFileHandle file, NativeOverlapped* overlapped, out uint bytesTransferred, uint milliseconds, bool alertable);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr eventAttributes, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
