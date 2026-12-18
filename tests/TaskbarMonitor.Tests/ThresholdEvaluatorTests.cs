using TaskbarMonitor.Core.Formatting;
using TaskbarMonitor.Core.Models;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class ThresholdEvaluatorTests
{
    [Theory]
    [InlineData(null, SeverityLevel.Normal)]
    [InlineData(double.NaN, SeverityLevel.Normal)]
    [InlineData(74.9, SeverityLevel.Normal)]
    [InlineData(75.0, SeverityLevel.Warning)]
    [InlineData(84.9, SeverityLevel.Warning)]
    [InlineData(85.0, SeverityLevel.Critical)]
    [InlineData(102.0, SeverityLevel.Critical)]
    public void EvaluateTemperature_MatchesExactBoundaries(double? tempC, SeverityLevel expected)
    {
        Assert.Equal(expected, ThresholdEvaluator.EvaluateTemperature(tempC));
    }

    [Theory]
    [InlineData(null, SeverityLevel.Normal)]
    [InlineData(double.PositiveInfinity, SeverityLevel.Normal)]
    [InlineData(84.9, SeverityLevel.Normal)]
    [InlineData(85.0, SeverityLevel.Warning)]
    [InlineData(94.9, SeverityLevel.Warning)]
    [InlineData(95.0, SeverityLevel.Critical)]
    [InlineData(100.0, SeverityLevel.Critical)]
    public void EvaluateLoad_MatchesExactBoundaries(double? pct, SeverityLevel expected)
    {
        Assert.Equal(expected, ThresholdEvaluator.EvaluateLoad(pct));
    }

    [Theory]
    [InlineData(null, SeverityLevel.Normal)]
    [InlineData(64.9, SeverityLevel.Normal)]
    [InlineData(65.0, SeverityLevel.Warning)]
    [InlineData(74.9, SeverityLevel.Warning)]
    [InlineData(75.0, SeverityLevel.Critical)]
    public void EvaluateStorageTemperature_MatchesBoundaries(double? tempC, SeverityLevel expected)
    {
        Assert.Equal(expected, ThresholdEvaluator.EvaluateStorageTemperature(tempC));
    }

    [Theory]
    [InlineData(null, BatteryChargeStatus.Discharging, SeverityLevel.Normal)]
    [InlineData(10.0, BatteryChargeStatus.Charging, SeverityLevel.Normal)]
    [InlineData(21.0, BatteryChargeStatus.Discharging, SeverityLevel.Normal)]
    [InlineData(20.0, BatteryChargeStatus.Discharging, SeverityLevel.Warning)]
    [InlineData(10.0, BatteryChargeStatus.Discharging, SeverityLevel.Critical)]
    public void EvaluateBatteryLevel_WarnsOnlyWhenDischarging(double? pct, BatteryChargeStatus status, SeverityLevel expected)
    {
        Assert.Equal(expected, ThresholdEvaluator.EvaluateBatteryLevel(pct, status));
    }
}
