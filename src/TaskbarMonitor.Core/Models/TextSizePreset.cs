using System.Text.Json.Serialization;

namespace TaskbarMonitor.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TextSizePreset
{
    Small = 0,
    Normal = 1,
    Large = 2,
    ExtraLarge = 3
}
