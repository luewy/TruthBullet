using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TruthBullet.Models;

public partial class ServerEntry : ObservableObject
{
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Лобби";
    public string Map { get; set; } = string.Empty;
    public int PlayersOnline { get; set; }
    public int MaxPlayers { get; set; }

    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isSelected;

    [JsonIgnore]
    public int? PingMs { get; set; }

    [JsonIgnore]
    public bool IsResponding { get; set; }

    [JsonIgnore]
    public bool HasMap => !string.IsNullOrWhiteSpace(Map);

    [JsonIgnore]
    public bool HasOnlineInfo => MaxPlayers > 0;

    [JsonIgnore]
    public bool HasPing => PingMs.HasValue;

    [JsonIgnore]
    public string OnlineDisplay => MaxPlayers > 0 ? $"{PlayersOnline} / {MaxPlayers}" : "—";

    [JsonIgnore]
    public string PingDisplay => PingMs.HasValue ? $"{PingMs.Value} ms" : "—";

    [JsonIgnore]
    public double FillRatio => MaxPlayers > 0
        ? Math.Clamp((double)PlayersOnline / MaxPlayers, 0.0, 1.0)
        : 0.0;

    [JsonIgnore]
    public double FillPercent => Math.Round(FillRatio * 100.0);

    [JsonIgnore]
    public string FillPercentDisplay => MaxPlayers > 0 ? $"{FillPercent:0}%" : "—";

    [JsonIgnore]
    public bool IsLowLoad => MaxPlayers > 0 && FillPercent < 70;

    [JsonIgnore]
    public bool IsMediumLoad => MaxPlayers > 0 && FillPercent is >= 70 and < 90;

    [JsonIgnore]
    public bool IsHighLoad => MaxPlayers > 0 && FillPercent >= 90;
}
