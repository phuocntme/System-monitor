using TaskbarMonitor.Core.Logic;
using TaskbarMonitor.Core.Models;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class PowerCalculatorTests
{
    [Fact]
    public void Calculate_OnBatteryDischarging_UsesBatteryAsWholeSystemTotalAndComputesOther()
    {
        var battery = new BatteryInfo(BatteryChargeStatus.Discharging, 65, 28.0, 95, 15.4, 3600);

        SystemPowerInfo info = PowerCalculator.Calculate(
            cpuPackageWatts: 12.5,
            dramWatts: 1.5,
            selectedGpuWatts: 4.0,
            selectedGpuIsDiscrete: true,
            battery: battery);

        Assert.Equal(SystemPowerSource.BatteryWholeSystem, info.Source);
        Assert.Equal(28.0, info.TotalWatts);
        Assert.Equal(18.0, info.ComputeWatts);
        Assert.Equal(10.0, info.OtherSystemWatts);
    }

    [Fact]
    public void Calculate_OnBatteryDischarging_WhenComputeExceedsBattery_OtherIsNull()
    {
        var battery = new BatteryInfo(BatteryChargeStatus.Discharging, 65, 15.0, 95, 15.4, 3600);

        SystemPowerInfo info = PowerCalculator.Calculate(
            cpuPackageWatts: 18.0,
            dramWatts: null,
            selectedGpuWatts: null,
            selectedGpuIsDiscrete: false,
            battery: battery);

        Assert.Equal(SystemPowerSource.BatteryWholeSystem, info.Source);
        Assert.Equal(15.0, info.TotalWatts);
        Assert.Null(info.OtherSystemWatts);
    }

    [Fact]
    public void Calculate_OnAcDirect_DoesNotDoubleCountIntegratedGpu()
    {
        var idleBattery = new BatteryInfo(BatteryChargeStatus.PluggedInIdle, 80, 0.0, 95, 15.5, null);

        SystemPowerInfo info = PowerCalculator.Calculate(
            cpuPackageWatts: 22.0,
            dramWatts: 2.0,
            selectedGpuWatts: 6.0,
            selectedGpuIsDiscrete: false,
            battery: idleBattery);

        Assert.Equal(SystemPowerSource.AcComputeOnly, info.Source);
        Assert.Equal(24.0, info.TotalWatts);
        Assert.Null(info.GpuWatts);
    }

    [Fact]
    public void Calculate_OnAcDirectWithDiscreteGpu_SumsCpuDiscreteGpuAndDram()
    {
        var idleBattery = new BatteryInfo(BatteryChargeStatus.PluggedInIdle, 80, 0.0, 95, 15.5, null);

        SystemPowerInfo info = PowerCalculator.Calculate(
            cpuPackageWatts: 25.0,
            dramWatts: 2.5,
            selectedGpuWatts: 55.0,
            selectedGpuIsDiscrete: true,
            battery: idleBattery);

        Assert.Equal(SystemPowerSource.AcComputeOnly, info.Source);
        Assert.Equal(82.5, info.TotalWatts);
        Assert.Equal(55.0, info.GpuWatts);
    }

    [Fact]
    public void Calculate_OnAcCharging_SumsComputePlusChargeRate()
    {
        var chargingBattery = new BatteryInfo(BatteryChargeStatus.Charging, 45, 40.0, 95, 15.8, null);

        SystemPowerInfo info = PowerCalculator.Calculate(
            cpuPackageWatts: 20.0,
            dramWatts: 2.0,
            selectedGpuWatts: 10.0,
            selectedGpuIsDiscrete: true,
            battery: chargingBattery);

        Assert.Equal(SystemPowerSource.AcComputePlusCharge, info.Source);
        Assert.Equal(32.0, info.ComputeWatts);
        Assert.Equal(40.0, info.BatteryChargeWatts);
        Assert.Equal(72.0, info.TotalWatts);
    }

    [Fact]
    public void Calculate_WhenNoSensorsAvailable_ReturnsUnavailable()
    {
        SystemPowerInfo info = PowerCalculator.Calculate(null, null, null, false, null);

        Assert.Equal(SystemPowerSource.Unavailable, info.Source);
        Assert.Null(info.TotalWatts);
    }

    [Fact]
    public void Calculate_GuardsOutOfRangeCpuDramGpuAndBatteryBounds()
    {
        var bogusDischarging = new BatteryInfo(BatteryChargeStatus.Discharging, 78, 550.0, 99, 15.5, null);

        // All inputs out of range -> sanitized to null
        SystemPowerInfo allInvalid = PowerCalculator.Calculate(
            cpuPackageWatts: 450.0,
            dramWatts: 120.0,
            selectedGpuWatts: 650.0,
            selectedGpuIsDiscrete: true,
            battery: bogusDischarging);

        Assert.Equal(SystemPowerSource.Unavailable, allInvalid.Source);
        Assert.Null(allInvalid.TotalWatts);
        Assert.Null(allInvalid.CpuWatts);
        Assert.Null(allInvalid.GpuWatts);
        Assert.Null(allInvalid.DramWatts);

        // Valid CPU with bogus >=500W battery charging sentinel falls back to AcComputeOnly
        var bogusCharging = new BatteryInfo(BatteryChargeStatus.Charging, 78, 500.1, 99, 15.5, null);
        SystemPowerInfo acFallback = PowerCalculator.Calculate(
            cpuPackageWatts: 25.0,
            dramWatts: -5.0,
            selectedGpuWatts: double.NaN,
            selectedGpuIsDiscrete: true,
            battery: bogusCharging);

        Assert.Equal(SystemPowerSource.AcComputeOnly, acFallback.Source);
        Assert.Equal(25.0, acFallback.TotalWatts);
        Assert.Null(acFallback.BatteryChargeWatts);
        Assert.Null(acFallback.DramWatts);
        Assert.Null(acFallback.GpuWatts);
    }

    [Fact]
    public void GpuPowerTracker_RejectsNvmlSpikeAndHoldsLastValidUpToThreeGlitches()
    {
        var tracker = new GpuPowerTracker();
        const double enforcedLimit = 95.976;
        const double laptopCeiling = 220.0;

        // First tick being a spike produces null (no prior valid reading)
        Assert.Null(tracker.Update(590.006, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));

        // Valid reading establishes baseline
        Assert.Equal(12.98, tracker.Update(12.98, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));

        // Up to 3 consecutive glitches hold the last valid reading (against enforced limit & laptop ceiling)
        Assert.Equal(12.98, tracker.Update(590.006, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));
        Assert.Equal(12.98, tracker.Update(140.0, gpuLoadPct: 20.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));
        Assert.Equal(12.98, tracker.Update(590.006, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: null));

        // Valid tick resets consecutive glitch counter
        Assert.Equal(12.24, tracker.Update(12.24, gpuLoadPct: 3.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));

        // 3 glitches (including null when SelectGpuPowerWatts already rejected spike) hold 12.24, 4th returns null
        Assert.Equal(12.24, tracker.Update(null, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));
        Assert.Equal(12.24, tracker.Update(590.006, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));
        Assert.Equal(12.24, tracker.Update(null, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));
        Assert.Null(tracker.Update(590.006, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));

        // Recovery after expiration
        Assert.Equal(1.2, tracker.Update(1.2, gpuLoadPct: 0.0, maxValidWatts: laptopCeiling, enforcedLimitWatts: enforcedLimit));
    }

    [Fact]
    public void GpuPowerTracker_RejectsImpossibleIdleSpikeWhenEnforcedLimitUnknown()
    {
        var tracker = new GpuPowerTracker();

        Assert.Equal(18.0, tracker.Update(18.0, gpuLoadPct: 5.0, maxValidWatts: 600.0, enforcedLimitWatts: null));

        // >250W at <=10% load is rejected on desktop/laptop when enforced limit is unknown
        Assert.Equal(18.0, tracker.Update(300.0, gpuLoadPct: 5.0, maxValidWatts: 600.0, enforcedLimitWatts: null));
        Assert.Equal(18.0, tracker.Update(590.006, gpuLoadPct: 10.0, maxValidWatts: 600.0, enforcedLimitWatts: null));

        // >250W under real load (>10%) and <= maxValidWatts is accepted
        Assert.Equal(320.0, tracker.Update(320.0, gpuLoadPct: 85.0, maxValidWatts: 600.0, enforcedLimitWatts: null));

        tracker.Reset();
        Assert.Null(tracker.Update(null, gpuLoadPct: 0.0, maxValidWatts: 600.0, enforcedLimitWatts: null));
    }
}
