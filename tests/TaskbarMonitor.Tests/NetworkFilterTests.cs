using TaskbarMonitor.Core.Logic;
using Xunit;

namespace TaskbarMonitor.Tests;

public sealed class NetworkFilterTests
{
    [Fact]
    public void IsPhysicalAdapter_ExcludesVirtualWslLoopbackAndVpnAdapters()
    {
        var wifi = new NetworkAdapterSample("1", "Wi-Fi", "Intel(R) Wi-Fi 6E AX211", "Wireless80211", true, false, false, 100, 200);
        var eth = new NetworkAdapterSample("2", "Ethernet", "Realtek PCIe 2.5GbE Family Controller", "Ethernet", true, false, false, 100, 200);
        var wsl = new NetworkAdapterSample("3", "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", "Ethernet", true, false, false, 100, 200);
        var wg = new NetworkAdapterSample("4", "wg0", "WireGuard Tunnel", "Tunnel", true, false, true, 100, 200);
        var lo = new NetworkAdapterSample("5", "Loopback", "Software Loopback Interface 1", "Loopback", true, true, false, 100, 200);
        var down = new NetworkAdapterSample("6", "Ethernet 2", "Intel I225-V", "Ethernet", false, false, false, 0, 0);

        Assert.True(NetworkFilter.IsPhysicalAdapter(wifi));
        Assert.True(NetworkFilter.IsPhysicalAdapter(eth));
        Assert.False(NetworkFilter.IsPhysicalAdapter(wsl));
        Assert.False(NetworkFilter.IsPhysicalAdapter(wg));
        Assert.False(NetworkFilter.IsPhysicalAdapter(lo));
        Assert.False(NetworkFilter.IsPhysicalAdapter(down));
    }

    [Fact]
    public void NetworkSpeedTracker_SumsPhysicalAdaptersAndClampsResetDeltas()
    {
        var tracker = new NetworkSpeedTracker();

        var t0 = new[]
        {
            new NetworkAdapterSample("wifi", "Wi-Fi", "Intel Wi-Fi 6", "Wireless80211", true, false, false, 1000, 5000),
            new NetworkAdapterSample("eth", "Ethernet", "Realtek GbE", "Ethernet", true, false, false, 2000, 10000),
            new NetworkAdapterSample("wsl", "vEthernet (WSL)", "Hyper-V Virtual Ethernet", "Ethernet", true, false, false, 99999, 99999)
        };

        // First sample establishes baseline without spiking
        NetworkMeasurement m0 = tracker.Update(t0, null, 1.0);
        Assert.Equal(0, m0.UploadBytesPerSec);
        Assert.Equal(0, m0.DownloadBytesPerSec);
        Assert.Equal("Auto (2 physical)", m0.ActiveLabel);

        var t1 = new[]
        {
            new NetworkAdapterSample("wifi", "Wi-Fi", "Intel Wi-Fi 6", "Wireless80211", true, false, false, 2000, 9000),
            new NetworkAdapterSample("eth", "Ethernet", "Realtek GbE", "Ethernet", true, false, false, 3500, 12000),
            new NetworkAdapterSample("wsl", "vEthernet (WSL)", "Hyper-V Virtual Ethernet", "Ethernet", true, false, false, 500000, 500000)
        };

        NetworkMeasurement m1 = tracker.Update(t1, null, 1.0);
        Assert.Equal(2500, m1.UploadBytesPerSec, 2);
        Assert.Equal(6000, m1.DownloadBytesPerSec, 2);
        Assert.Equal(2500, m1.SessionUploadBytes);
        Assert.Equal(6000, m1.SessionDownloadBytes);

        // Counter reset on wifi (lower bytes than t1) clamps delta to 0 instead of negative
        var t2 = new[]
        {
            new NetworkAdapterSample("wifi", "Wi-Fi", "Intel Wi-Fi 6", "Wireless80211", true, false, false, 100, 100),
            new NetworkAdapterSample("eth", "Ethernet", "Realtek GbE", "Ethernet", true, false, false, 4000, 13000)
        };
        NetworkMeasurement m2 = tracker.Update(t2, null, 1.0);
        Assert.Equal(500, m2.UploadBytesPerSec, 2);
        Assert.Equal(1000, m2.DownloadBytesPerSec, 2);
    }

    [Fact]
    public void NetworkSpeedTracker_ManualSelectionAllowsSpecificAdapter()
    {
        var tracker = new NetworkSpeedTracker();
        var s0 = new[]
        {
            new NetworkAdapterSample("wg", "Work VPN", "WireGuard Tunnel", "Tunnel", true, false, true, 1000, 2000)
        };
        var s1 = new[]
        {
            new NetworkAdapterSample("wg", "Work VPN", "WireGuard Tunnel", "Tunnel", true, false, true, 3000, 10000)
        };

        tracker.Update(s0, "wg", 1.0);
        NetworkMeasurement m1 = tracker.Update(s1, "wg", 2.0);

        Assert.Equal("Work VPN", m1.ActiveLabel);
        Assert.Equal(1000, m1.UploadBytesPerSec, 2);
        Assert.Equal(4000, m1.DownloadBytesPerSec, 2);
    }
}
