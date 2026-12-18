using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TaskbarMonitor.Core.Models;
using BatteryChargeStatus = TaskbarMonitor.Core.Models.BatteryChargeStatus;

namespace TaskbarMonitor.Native;

internal readonly record struct BatteryIoctlSnapshot(
    BatteryChargeStatus Status,
    double? PowerWatts,
    double? VoltageVolts,
    double? HealthPercent,
    int? CycleCount);

internal static class BatteryIoctlReader
{
    private static readonly Guid GuidDevInterfaceBattery = new("72631E54-78A4-11D0-BCF7-00AA00B7B32A");

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x00000080;

    private const uint IoctlBatteryQueryTag = 0x00294040;
    private const uint IoctlBatteryQueryInformation = 0x00294044;
    private const uint IoctlBatteryQueryStatus = 0x0029404C;

    private const uint BatteryPowerOnline = 0x00000001;
    private const uint BatteryDischarging = 0x00000002;
    private const uint BatteryCharging = 0x00000004;
    private const uint BatteryCapacityRelative = 0x40000000;
    private const uint BatteryUnknownCapacity = 0xFFFFFFFF;
    private const uint BatteryUnknownVoltage = 0xFFFFFFFF;
    private const int BatteryUnknownRate = unchecked((int)0x80000000);
    private const int MaxPlausibleRateMilliwatts = 500_000;

    public static BatteryIoctlSnapshot? TryRead()
    {
        Guid batteryGuid = GuidDevInterfaceBattery;
        IntPtr hDevInfo = SetupDiGetClassDevs(
            ref batteryGuid,
            null,
            IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);

        if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            var interfaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };

            if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref batteryGuid, 0, ref interfaceData))
            {
                return null;
            }

            SetupDiGetDeviceInterfaceDetail(
                hDevInfo,
                ref interfaceData,
                IntPtr.Zero,
                0,
                out int requiredSize,
                IntPtr.Zero);

            if (requiredSize <= 4)
            {
                return null;
            }

            string? devicePath = null;
            IntPtr detailBuffer = Marshal.AllocHGlobal(requiredSize);
            try
            {
                int cbSize = IntPtr.Size == 8 ? 8 : 6;
                Marshal.WriteInt32(detailBuffer, cbSize);

                if (SetupDiGetDeviceInterfaceDetail(
                        hDevInfo,
                        ref interfaceData,
                        detailBuffer,
                        requiredSize,
                        out _,
                        IntPtr.Zero))
                {
                    devicePath = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(detailBuffer);
            }

            if (string.IsNullOrWhiteSpace(devicePath))
            {
                return null;
            }

            using SafeFileHandle handle = CreateFile(
                devicePath,
                GenericRead | GenericWrite,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                FileAttributeNormal,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                return null;
            }

            uint timeout = 0;
            if (!DeviceIoControl(
                    handle,
                    IoctlBatteryQueryTag,
                    ref timeout,
                    sizeof(uint),
                    out uint tag,
                    sizeof(uint),
                    out _,
                    IntPtr.Zero) || tag == 0)
            {
                return null;
            }

            var queryInfo = new BATTERY_QUERY_INFORMATION
            {
                BatteryTag = tag,
                InformationLevel = 0, // BatteryInformation
                AtRate = 0
            };

            double? healthPct = null;
            int? cycleCount = null;
            if (DeviceIoControl(
                    handle,
                    IoctlBatteryQueryInformation,
                    ref queryInfo,
                    Marshal.SizeOf<BATTERY_QUERY_INFORMATION>(),
                    out BATTERY_INFORMATION batInfo,
                    Marshal.SizeOf<BATTERY_INFORMATION>(),
                    out _,
                    IntPtr.Zero))
            {
                if ((batInfo.Capabilities & BatteryCapacityRelative) == 0 &&
                    batInfo.DesignedCapacity != BatteryUnknownCapacity &&
                    batInfo.FullChargedCapacity != BatteryUnknownCapacity &&
                    batInfo.DesignedCapacity > 0 &&
                    batInfo.FullChargedCapacity > 0)
                {
                    healthPct = Math.Clamp(
                        (batInfo.FullChargedCapacity / (double)batInfo.DesignedCapacity) * 100.0,
                        0.0,
                        100.0);
                }

                if (batInfo.CycleCount > 0)
                {
                    cycleCount = (int)batInfo.CycleCount;
                }
            }

            var waitStatus = new BATTERY_WAIT_STATUS
            {
                BatteryTag = tag
            };

            BatteryChargeStatus chargeStatus = BatteryChargeStatus.Unknown;
            double? powerWatts = null;
            double? voltageVolts = null;

            if (DeviceIoControl(
                    handle,
                    IoctlBatteryQueryStatus,
                    ref waitStatus,
                    Marshal.SizeOf<BATTERY_WAIT_STATUS>(),
                    out BATTERY_STATUS batStatus,
                    Marshal.SizeOf<BATTERY_STATUS>(),
                    out _,
                    IntPtr.Zero))
            {
                if (batStatus.Voltage != BatteryUnknownVoltage && batStatus.Voltage is > 0 and < 100_000)
                {
                    voltageVolts = batStatus.Voltage / 1000.0;
                }

                bool hasRate = batStatus.Rate != BatteryUnknownRate &&
                               Math.Abs(batStatus.Rate) < MaxPlausibleRateMilliwatts;
                if ((batStatus.PowerState & BatteryCharging) != 0)
                {
                    chargeStatus = BatteryChargeStatus.Charging;
                    powerWatts = hasRate ? Math.Abs(batStatus.Rate) / 1000.0 : null;
                }
                else if ((batStatus.PowerState & BatteryDischarging) != 0)
                {
                    chargeStatus = BatteryChargeStatus.Discharging;
                    powerWatts = hasRate ? Math.Abs(batStatus.Rate) / 1000.0 : null;
                }
                else if ((batStatus.PowerState & BatteryPowerOnline) != 0)
                {
                    chargeStatus = BatteryChargeStatus.PluggedInIdle;
                    powerWatts = hasRate
                        ? Math.Abs(batStatus.Rate) / 1000.0
                        : (batStatus.Rate == BatteryUnknownRate ? 0.0 : null);
                }
            }

            return new BatteryIoctlSnapshot(chargeStatus, powerWatts, voltageVolts, healthPct, cycleCount);
        }
        catch
        {
            return null;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_QUERY_INFORMATION
    {
        public uint BatteryTag;
        public int InformationLevel;
        public int AtRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_INFORMATION
    {
        public uint Capabilities;
        public byte Technology;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public uint Chemistry;
        public uint DesignedCapacity;
        public uint FullChargedCapacity;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
        public uint CriticalBias;
        public uint CycleCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_WAIT_STATUS
    {
        public uint BatteryTag;
        public uint Timeout;
        public uint PowerState;
        public uint LowCapacity;
        public uint HighCapacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BATTERY_STATUS
    {
        public uint PowerState;
        public uint Capacity;
        public uint Voltage;
        public int Rate;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        int deviceInterfaceDetailDataSize,
        out int requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref uint lpInBuffer,
        int nInBufferSize,
        out uint lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref BATTERY_QUERY_INFORMATION lpInBuffer,
        int nInBufferSize,
        out BATTERY_INFORMATION lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref BATTERY_WAIT_STATUS lpInBuffer,
        int nInBufferSize,
        out BATTERY_STATUS lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);
}
