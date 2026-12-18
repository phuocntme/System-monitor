using TaskbarMonitor.Core.Models;

namespace TaskbarMonitor.Core.Formatting;

/// <summary>
/// Evaluates load and temperature values against fixed alert thresholds.
/// </summary>
public static class ThresholdEvaluator
{
    public const double TempWarningC = 75.0;
    public const double TempCriticalC = 85.0;
    public const double StorageTempWarningC = 65.0;
    public const double StorageTempCriticalC = 75.0;
    public const double LoadWarningPercent = 85.0;
    public const double LoadCriticalPercent = 95.0;
    public const double BatteryLowWarningPercent = 20.0;
    public const double BatteryLowCriticalPercent = 10.0;

    public static SeverityLevel EvaluateTemperature(double? tempC)
    {
        if (!tempC.HasValue || double.IsNaN(tempC.Value) || double.IsInfinity(tempC.Value))
        {
            return SeverityLevel.Normal;
        }

        if (tempC.Value >= TempCriticalC)
        {
            return SeverityLevel.Critical;
        }

        return tempC.Value >= TempWarningC ? SeverityLevel.Warning : SeverityLevel.Normal;
    }

    public static SeverityLevel EvaluateLoad(double? percent)
    {
        if (!percent.HasValue || double.IsNaN(percent.Value) || double.IsInfinity(percent.Value))
        {
            return SeverityLevel.Normal;
        }

        if (percent.Value >= LoadCriticalPercent)
        {
            return SeverityLevel.Critical;
        }

        return percent.Value >= LoadWarningPercent ? SeverityLevel.Warning : SeverityLevel.Normal;
    }

    public static SeverityLevel EvaluateStorageTemperature(double? tempC)
    {
        if (!tempC.HasValue || double.IsNaN(tempC.Value) || double.IsInfinity(tempC.Value))
        {
            return SeverityLevel.Normal;
        }

        if (tempC.Value >= StorageTempCriticalC)
        {
            return SeverityLevel.Critical;
        }

        return tempC.Value >= StorageTempWarningC ? SeverityLevel.Warning : SeverityLevel.Normal;
    }

    public static SeverityLevel EvaluateBatteryLevel(double? chargePercent, BatteryChargeStatus status)
    {
        if (status != BatteryChargeStatus.Discharging ||
            !chargePercent.HasValue ||
            double.IsNaN(chargePercent.Value) ||
            double.IsInfinity(chargePercent.Value))
        {
            return SeverityLevel.Normal;
        }

        if (chargePercent.Value <= BatteryLowCriticalPercent)
        {
            return SeverityLevel.Critical;
        }

        return chargePercent.Value <= BatteryLowWarningPercent ? SeverityLevel.Warning : SeverityLevel.Normal;
    }
}
