namespace HomeMaintenanceMAUI.Services;

/// <summary>Registers an operating-system launch independently of the app's open windows.</summary>
internal interface IBackgroundReminderScheduler {
  /// <summary>Reports whether this platform can schedule the background launch.</summary>
  bool IsSupported { get; }

  /// <summary>Creates/replaces the daily schedule or removes it when disabled.</summary>
  void Apply(BackgroundReminderSettings settings);

  /// <summary>Checks whether the current executable still has its registered schedule.</summary>
  bool IsRegistered(BackgroundReminderSettings settings);
}

/// <summary>
/// Keeps the reminder setting unavailable on platforms without this Windows feature.
/// </summary>
internal sealed class UnsupportedBackgroundReminderScheduler : IBackgroundReminderScheduler {
  /// <inheritdoc />
  public bool IsSupported => false;

  /// <inheritdoc />
  public void Apply(BackgroundReminderSettings settings) {
    throw new PlatformNotSupportedException("Closed-app reminders are available on Windows.");
  }

  /// <inheritdoc />
  public bool IsRegistered(BackgroundReminderSettings settings) => false;
}
