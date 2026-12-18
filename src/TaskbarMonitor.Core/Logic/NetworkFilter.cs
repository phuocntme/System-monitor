namespace TaskbarMonitor.Core.Logic;

public sealed record NetworkAdapterSample(
    string Id,
    string Name,
    string Description,
    string InterfaceTypeName,
    bool IsUp,
    bool IsLoopback,
    bool IsTunnel,
    long BytesSent,
    long BytesReceived);

public sealed record NetworkMeasurement(
    double UploadBytesPerSec,
    double DownloadBytesPerSec,
    long SessionUploadBytes,
    long SessionDownloadBytes,
    string ActiveLabel);

public static class NetworkFilter
{
    private static readonly string[] ExcludedKeywords =
    [
        "virtual",
        "vethernet",
        "wsl",
        "hyper-v",
        "vmware",
        "virtualbox",
        "vbox",
        "loopback",
        "pseudo",
        "npcap",
        "tap-windows",
        "wintun",
        "wireguard",
        "zerotier",
        "tailscale",
        "bluetooth",
        "teredo",
        "isatap",
        "miniport",
        "qos packet",
        "wfp ",
        "lightweight filter",
        "docker",
        "openvpn"
    ];

    public static bool IsPhysicalAdapter(NetworkAdapterSample adapter)
    {
        if (!adapter.IsUp || adapter.IsLoopback || adapter.IsTunnel)
        {
            return false;
        }

        if (string.Equals(adapter.InterfaceTypeName, "Loopback", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(adapter.InterfaceTypeName, "Tunnel", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(adapter.InterfaceTypeName, "Ppp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string combined = $"{adapter.Name} {adapter.Description}";
        foreach (string keyword in ExcludedKeywords)
        {
            if (combined.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Tracks byte counter deltas across 1-second samples to compute Upload/Download throughput.
/// </summary>
public sealed class NetworkSpeedTracker
{
    private readonly Dictionary<string, (long Sent, long Received)> _previousByAdapter = new(StringComparer.Ordinal);
    private long _sessionUploadBytes;
    private long _sessionDownloadBytes;

    public NetworkMeasurement Update(
        IReadOnlyList<NetworkAdapterSample> samples,
        string? selectedAdapterId,
        double elapsedSeconds)
    {
        if (samples.Count == 0)
        {
            return new NetworkMeasurement(0, 0, _sessionUploadBytes, _sessionDownloadBytes, "Disconnected");
        }

        List<NetworkAdapterSample> targets;
        string label;

        if (!string.IsNullOrWhiteSpace(selectedAdapterId))
        {
            NetworkAdapterSample? selected = null;
            foreach (NetworkAdapterSample sample in samples)
            {
                if (string.Equals(sample.Id, selectedAdapterId, StringComparison.Ordinal))
                {
                    selected = sample;
                    break;
                }
            }

            if (selected is null || !selected.IsUp)
            {
                return new NetworkMeasurement(0, 0, _sessionUploadBytes, _sessionDownloadBytes, "Disconnected");
            }

            targets = [selected];
            label = selected.Name;
        }
        else
        {
            targets = new List<NetworkAdapterSample>();
            foreach (NetworkAdapterSample sample in samples)
            {
                if (NetworkFilter.IsPhysicalAdapter(sample))
                {
                    targets.Add(sample);
                }
            }

            if (targets.Count == 0)
            {
                return new NetworkMeasurement(0, 0, _sessionUploadBytes, _sessionDownloadBytes, "Disconnected");
            }

            label = targets.Count == 1 ? targets[0].Name : $"Auto ({targets.Count} physical)";
        }

        bool validElapsed = !double.IsNaN(elapsedSeconds) && !double.IsInfinity(elapsedSeconds) && elapsedSeconds > 0.05;
        long totalDeltaSent = 0;
        long totalDeltaReceived = 0;

        foreach (NetworkAdapterSample adapter in targets)
        {
            if (_previousByAdapter.TryGetValue(adapter.Id, out (long Sent, long Received) prev))
            {
                if (validElapsed)
                {
                    long deltaSent = adapter.BytesSent >= prev.Sent ? adapter.BytesSent - prev.Sent : 0;
                    long deltaReceived = adapter.BytesReceived >= prev.Received ? adapter.BytesReceived - prev.Received : 0;
                    totalDeltaSent += deltaSent;
                    totalDeltaReceived += deltaReceived;
                }
            }

            _previousByAdapter[adapter.Id] = (adapter.BytesSent, adapter.BytesReceived);
        }

        if (!validElapsed)
        {
            return new NetworkMeasurement(0, 0, _sessionUploadBytes, _sessionDownloadBytes, label);
        }

        _sessionUploadBytes += totalDeltaSent;
        _sessionDownloadBytes += totalDeltaReceived;

        return new NetworkMeasurement(
            totalDeltaSent / elapsedSeconds,
            totalDeltaReceived / elapsedSeconds,
            _sessionUploadBytes,
            _sessionDownloadBytes,
            label);
    }

    public void Reset()
    {
        _previousByAdapter.Clear();
        _sessionUploadBytes = 0;
        _sessionDownloadBytes = 0;
    }
}
