using System.Text.Json.Serialization;

namespace HomeMaintenanceMAUI.Services;

/// <summary>Stores the explicitly enabled account and daily local reminder time.</summary>
internal sealed record BackgroundReminderSettings(
    bool Enabled = false,
    string? Username = null,
    int Hour = 9,
    int Minute = 0,
    Guid Revision = default,
    DateTime? LastSentDate = null) {
  /// <summary>Exposes the selected wall-clock time to the settings TimePicker.</summary>
  [JsonIgnore]
  internal TimeSpan DailyTime => new(Hour, Minute, 0);
}
