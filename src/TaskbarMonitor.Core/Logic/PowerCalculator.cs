using TaskbarMonitor.Core.Models;

namespace TaskbarMonitor.Core.Logic;

/// <summary>
/// Computes total system power consumption across Battery BMS, CPU Package, discrete GPU, and DRAM.
/// </summary>
public static class PowerCalculator
{
    private const double MaxCpuPackageWatts = 400.0;
    private const double MaxDramWatts = 100.0;
    private const double MaxGpuWatts = 600.0;
    private const double MaxBatteryWatts = 500.0;

    public static SystemPowerInfo Calculate(
        double? cpuPackageWatts,
        double? dramWatts,
        double? selectedGpuWatts,
        bool selectedGpuIsDiscrete,
        BatteryInfo? battery)
    {
        double? validCpuWatts = SanitizeWatts(cpuPackageWatts, MaxCpuPackageWatts);
        double? validDramWatts = SanitizeWatts(dramWatts, MaxDramWatts);
        double? validSelectedGpuWatts = SanitizeWatts(selectedGpuWatts, MaxGpuWatts);
        double? validBatteryWatts = battery is not null ? SanitizeWatts(battery.PowerWatts, MaxBatteryWatts) : null;

        double? discreteGpuWatts = selectedGpuIsDiscrete ? validSelectedGpuWatts : null;

        // Integrated GPU draw is already included inside Intel/AMD CPU Package power.
        double? computeWatts;
        double? effectiveGpuWatts;
        if (validCpuWatts.HasValue)
        {
            effectiveGpuWatts = discreteGpuWatts;
            computeWatts = validCpuWatts.Value + (discreteGpuWatts ?? 0.0) + (validDramWatts ?? 0.0);
        }
        else if (validSelectedGpuWatts.HasValue || validDramWatts.HasValue)
        {
            effectiveGpuWatts = validSelectedGpuWatts;
            computeWatts = (validSelectedGpuWatts ?? 0.0) + (validDramWatts ?? 0.0);
        }
        else
        {
            effectiveGpuWatts = null;
            computeWatts = null;
        }

        if (battery?.Status == BatteryChargeStatus.Discharging && validBatteryWatts is > 0.5)
        {
            double total = validBatteryWatts.Value;
            double? other = computeWatts.HasValue && total >= computeWatts.Value
                ? total - computeWatts.Value
                : null;

            return new SystemPowerInfo(
                SystemPowerSource.BatteryWholeSystem,
                total,
                computeWatts,
                validCpuWatts,
                effectiveGpuWatts,
                validDramWatts,
                null,
                other);
        }

        if (battery?.Status == BatteryChargeStatus.Charging &&
            validBatteryWatts is > 0.5 &&
            computeWatts.HasValue)
        {
            double chargeWatts = validBatteryWatts.Value;
            return new SystemPowerInfo(
                SystemPowerSource.AcComputePlusCharge,
                computeWatts.Value + chargeWatts,
                computeWatts,
                validCpuWatts,
                effectiveGpuWatts,
                validDramWatts,
                chargeWatts,
                null);
        }

        if (computeWatts.HasValue)
        {
            return new SystemPowerInfo(
                SystemPowerSource.AcComputeOnly,
                computeWatts.Value,
                computeWatts,
                validCpuWatts,
                effectiveGpuWatts,
                validDramWatts,
                null,
                null);
        }

        return new SystemPowerInfo(
            SystemPowerSource.Unavailable,
            null,
            null,
            validCpuWatts,
            validSelectedGpuWatts,
            validDramWatts,
            null,
            null);
    }

    private static double? SanitizeWatts(double? value, double maxWatts)
    {
        if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
        {
            return null;
        }

        return value.Value >= 0.0 && value.Value <= maxWatts ? value.Value : null;
    }
}

/// <summary>
/// Filters transient GPU power sensor glitches (such as bogus NVML spikes) while holding
/// the last valid reading across brief glitch bursts.
/// </summary>
public sealed class GpuPowerTracker
{
    private const int MaxConsecutiveGlitches = 3;
    private const double EnforcedLimitMultiplier = 1.35;
    private const double IdleSpikeThresholdWatts = 250.0;
    private const double IdleLoadThresholdPercent = 10.0;

    private double? _lastValidWatts;
    private int _consecutiveGlitches;

    public double? Update(
        double? rawWatts,
        double? gpuLoadPct,
        double maxValidWatts = 600.0,
        double? enforcedLimitWatts = null)
    {
        if (IsPlausibleReading(rawWatts, gpuLoadPct, maxValidWatts, enforcedLimitWatts))
        {
            _lastValidWatts = rawWatts!.Value;
            _consecutiveGlitches = 0;
            return _lastValidWatts;
        }

        if (!_lastValidWatts.HasValue)
        {
            return null;
        }

        _consecutiveGlitches++;
        if (_consecutiveGlitches <= MaxConsecutiveGlitches)
        {
            return _lastValidWatts;
        }

        _lastValidWatts = null;
        return null;
    }

    public void Reset()
    {
        _lastValidWatts = null;
        _consecutiveGlitches = 0;
    }

    private static bool IsPlausibleReading(
        double? rawWatts,
        double? gpuLoadPct,
        double maxValidWatts,
        double? enforcedLimitWatts)
    {
        if (!rawWatts.HasValue || double.IsNaN(rawWatts.Value) || double.IsInfinity(rawWatts.Value))
        {
            return false;
        }

        if (double.IsNaN(maxValidWatts) || double.IsInfinity(maxValidWatts) || maxValidWatts <= 0.0)
        {
            return false;
        }

        double watts = rawWatts.Value;
        if (watts < 0.0 || watts > maxValidWatts)
        {
            return false;
        }

        bool hasEnforcedLimit = enforcedLimitWatts.HasValue &&
                                !double.IsNaN(enforcedLimitWatts.Value) &&
                                !double.IsInfinity(enforcedLimitWatts.Value) &&
                                enforcedLimitWatts.Value > 0.0;

        if (hasEnforcedLimit)
        {
            double enforcedCeiling = enforcedLimitWatts!.Value * EnforcedLimitMultiplier;
            if (watts > enforcedCeiling)
            {
                return false;
            }
        }
        else if (watts > IdleSpikeThresholdWatts &&
                 gpuLoadPct is >= 0.0 and <= IdleLoadThresholdPercent)
        {
            return false;
        }

        return true;
    }
}
