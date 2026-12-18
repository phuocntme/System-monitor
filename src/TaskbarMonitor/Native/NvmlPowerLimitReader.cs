using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarMonitor.Native;

/// <summary>
/// Safely queries NVIDIA NVML power limits without ever unloading NVML while LibreHardwareMonitor uses it.
/// </summary>
internal static class NvmlPowerLimitReader
{
    private const int NvmlSuccess = 0;
    private const uint MinPlausibleLimitMilliwatts = 1_000;
    private const uint MaxPlausibleLimitMilliwatts = 1_000_000;

    private static readonly object Sync = new();
    private static bool _initAttempted;
    private static bool _available;

    private static NvmlDeviceGetCountDelegate? _getCount;
    private static NvmlDeviceGetHandleByIndexDelegate? _getHandleByIndex;
    private static NvmlDeviceGetNameDelegate? _getName;
    private static NvmlDeviceGetPowerLimitDelegate? _getEnforcedPowerLimit;
    private static NvmlDeviceGetPowerLimitDelegate? _getPowerManagementLimit;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetCountDelegate(out uint deviceCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexDelegate(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetNameDelegate(IntPtr device, byte[] name, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetPowerLimitDelegate(IntPtr device, out uint limitMilliwatts);

    public static double? TryGetPowerLimitWatts(int nvidiaIndex, string? expectedName = null)
    {
        if (nvidiaIndex < 0)
        {
            return null;
        }

        try
        {
            lock (Sync)
            {
                if (!EnsureInitialized())
                {
                    return null;
                }

                IntPtr device = ResolveDeviceHandle((uint)nvidiaIndex, expectedName);
                if (device == IntPtr.Zero)
                {
                    return null;
                }

                if (_getEnforcedPowerLimit is not null &&
                    _getEnforcedPowerLimit(device, out uint enforcedMw) == NvmlSuccess &&
                    enforcedMw is > MinPlausibleLimitMilliwatts and < MaxPlausibleLimitMilliwatts)
                {
                    return enforcedMw / 1000.0;
                }

                if (_getPowerManagementLimit is not null &&
                    _getPowerManagementLimit(device, out uint managementMw) == NvmlSuccess &&
                    managementMw is > MinPlausibleLimitMilliwatts and < MaxPlausibleLimitMilliwatts)
                {
                    return managementMw / 1000.0;
                }

                return null;
            }
        }
        catch
        {
            return null;
        }
    }

    private static bool EnsureInitialized()
    {
        if (_initAttempted)
        {
            return _available;
        }

        _initAttempted = true;

        IntPtr libraryHandle = TryLoadNvml();
        if (libraryHandle == IntPtr.Zero)
        {
            return false;
        }

        var init = ResolveExport<NvmlInitDelegate>(libraryHandle, "nvmlInit_v2") ??
                   ResolveExport<NvmlInitDelegate>(libraryHandle, "nvmlInit");
        _getHandleByIndex = ResolveExport<NvmlDeviceGetHandleByIndexDelegate>(libraryHandle, "nvmlDeviceGetHandleByIndex_v2") ??
                            ResolveExport<NvmlDeviceGetHandleByIndexDelegate>(libraryHandle, "nvmlDeviceGetHandleByIndex");
        _getCount = ResolveExport<NvmlDeviceGetCountDelegate>(libraryHandle, "nvmlDeviceGetCount_v2") ??
                    ResolveExport<NvmlDeviceGetCountDelegate>(libraryHandle, "nvmlDeviceGetCount");
        _getName = ResolveExport<NvmlDeviceGetNameDelegate>(libraryHandle, "nvmlDeviceGetName");
        _getEnforcedPowerLimit = ResolveExport<NvmlDeviceGetPowerLimitDelegate>(libraryHandle, "nvmlDeviceGetEnforcedPowerLimit");
        _getPowerManagementLimit = ResolveExport<NvmlDeviceGetPowerLimitDelegate>(libraryHandle, "nvmlDeviceGetPowerManagementLimit");

        if (init is null ||
            _getHandleByIndex is null ||
            (_getEnforcedPowerLimit is null && _getPowerManagementLimit is null))
        {
            return false;
        }

        if (init() != NvmlSuccess)
        {
            return false;
        }

        // Intentionally never call nvmlShutdown() or NativeLibrary.Free() because LibreHardwareMonitor
        // shares the in-process NVML initialization state.
        _available = true;
        return true;
    }

    private static IntPtr TryLoadNvml()
    {
        if (NativeLibrary.TryLoad("nvml.dll", out IntPtr handle))
        {
            return handle;
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            string nvsmiPath = Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI", "nvml.dll");
            if (File.Exists(nvsmiPath) && NativeLibrary.TryLoad(nvsmiPath, out handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    private static TDelegate? ResolveExport<TDelegate>(IntPtr libraryHandle, string exportName)
        where TDelegate : Delegate
    {
        return NativeLibrary.TryGetExport(libraryHandle, exportName, out IntPtr address)
            ? Marshal.GetDelegateForFunctionPointer<TDelegate>(address)
            : null;
    }

    private static IntPtr ResolveDeviceHandle(uint preferredIndex, string? expectedName)
    {
        if (_getHandleByIndex is null)
        {
            return IntPtr.Zero;
        }

        uint count = 0;
        bool hasCount = _getCount is not null && _getCount(out count) == NvmlSuccess;
        if (hasCount && count == 0)
        {
            return IntPtr.Zero;
        }

        IntPtr preferredHandle = IntPtr.Zero;
        if ((!hasCount || preferredIndex < count) &&
            _getHandleByIndex(preferredIndex, out IntPtr handle) == NvmlSuccess &&
            handle != IntPtr.Zero)
        {
            preferredHandle = handle;
            if (string.IsNullOrWhiteSpace(expectedName) ||
                _getName is null ||
                NamesMatch(ReadDeviceName(handle), expectedName))
            {
                return handle;
            }
        }

        if (hasCount && !string.IsNullOrWhiteSpace(expectedName) && _getName is not null)
        {
            for (uint i = 0; i < count; i++)
            {
                if (i == preferredIndex)
                {
                    continue;
                }

                if (_getHandleByIndex(i, out IntPtr candidate) == NvmlSuccess &&
                    candidate != IntPtr.Zero &&
                    NamesMatch(ReadDeviceName(candidate), expectedName))
                {
                    return candidate;
                }
            }
        }

        return preferredHandle;
    }

    private static string? ReadDeviceName(IntPtr device)
    {
        if (_getName is null)
        {
            return null;
        }

        byte[] buffer = new byte[128];
        if (_getName(device, buffer, (uint)buffer.Length) != NvmlSuccess)
        {
            return null;
        }

        int nullIdx = Array.IndexOf(buffer, (byte)0);
        int len = nullIdx >= 0 ? nullIdx : buffer.Length;
        return Encoding.UTF8.GetString(buffer, 0, len).Trim();
    }

    private static bool NamesMatch(string? nvmlName, string expectedName)
    {
        if (string.IsNullOrWhiteSpace(nvmlName))
        {
            return false;
        }

        return string.Equals(nvmlName, expectedName, StringComparison.OrdinalIgnoreCase) ||
               expectedName.Contains(nvmlName, StringComparison.OrdinalIgnoreCase) ||
               nvmlName.Contains(expectedName, StringComparison.OrdinalIgnoreCase);
    }
}
