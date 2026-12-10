using System.Text.Json;

namespace HomeMaintenanceMAUI.Services;

/// <summary>
/// Coordinates opt-in scheduling, account selection, and daily reminder delivery.
/// </summary>
internal sealed class BackgroundReminderService {
  /// <summary>Identifies the launch mode used only by the Windows scheduled task.</summary>
  internal const string LaunchArgument = "--background-reminders";

  private readonly string _settingsPath;
  private readonly IBackgroundReminderScheduler _scheduler;
  private readonly Func<string, string?> _buildMessage;
  private readonly Func<string?> _currentUsername;
  private readonly Func<DateTime> _now;

  /// <summary>
  /// Accepts isolated storage, scheduler, account, and clock dependencies for testing.
  /// </summary>
  internal BackgroundReminderService(string dataDirectory,
      IBackgroundReminderScheduler scheduler, Func<string, string?> buildMessage,
      Func<string?> currentUsername, Func<DateTime>? now = null) {
    _settingsPath = Path.Combine(dataDirectory, "background-reminders.json");
    _scheduler = scheduler;
    _buildMessage = buildMessage;
    _currentUsername = currentUsername;
    _now = now ?? (() => DateTime.Now);
  }

  /// <summary>Creates the normal service without changing settings or registering a task.</summary>
  internal static BackgroundReminderService Create(IBackgroundReminderScheduler scheduler) {
    return new BackgroundReminderService(FileSystem.AppDataDirectory, scheduler, BuildMessage,
        () => UserSession.CurrentAccount?.GetAccountUserName());
  }

  /// <summary>Reports platform support without opting the user into any reminders.</summary>
  internal bool IsSupported => _scheduler.IsSupported;

  /// <summary>Loads the saved choice; absent settings default to disabled at 9 AM.</summary>
  internal BackgroundReminderSettings ReadSettings() {
    if (!File.Exists(_settingsPath)) {
      return new BackgroundReminderSettings();
    }

    try {
      BackgroundReminderSettings settings =
          JsonSerializer.Deserialize<BackgroundReminderSettings>(File.ReadAllText(_settingsPath))
          ?? throw new InvalidDataException("The reminder settings are empty.");
      Validate(settings);
      return settings;
    } catch (JsonException ex) {
      throw new InvalidDataException("The reminder settings could not be read.", ex);
    }
  }

  /// <summary>
  /// Checks Windows registration off the UI thread, including executable/time changes.
  /// </summary>
  internal Task<bool> IsRegisteredAsync(BackgroundReminderSettings settings) {
    return Task.Run(() => _scheduler.IsRegistered(settings));
  }

  /// <summary>
  /// Applies only the signed-in account's explicit choice and rolls back failed changes.
  /// </summary>
  internal Task<BackgroundReminderSettings> SaveAsync(BackgroundReminderSettings expected,
      string username, bool enabled, TimeSpan time) {
    if (time < TimeSpan.Zero || time >= TimeSpan.FromDays(1)) {
      throw new ArgumentOutOfRangeException(nameof(time));
    }

    return Task.Run(() => {
      if (!IsSupported) {
        throw new PlatformNotSupportedException("Closed-app reminders are Windows-only.");
      }
      Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
      using FileStream settingsLock = AcquireLock();
      BackgroundReminderSettings original = ReadSettings();
      if (original.Revision != expected.Revision) {
        throw new InvalidOperationException("Reminder settings changed. Reload and try again.");
      }
      EnsureAccount(username);
      BackgroundReminderSettings updated = new(enabled, username, time.Hours, time.Minutes,
          Guid.NewGuid(), string.Equals(original.Username, username, StringComparison.Ordinal)
              ? original.LastSentDate : null);
      Validate(updated);

      // BEFORE: No operating-system reminder schedule or reminder configuration existed.
      // WHY: Login-only notifications cannot run after the user closes the application.
      // AFTER: Apply the explicit Windows schedule and atomically save its account/time;
      // roll the schedule back if either registration or the configuration save fails.
      try {
        _scheduler.Apply(updated);
        EnsureAccount(username);
        WriteSettings(updated);
        return updated;
      } catch (Exception updateError) {
        try {
          _scheduler.Apply(original);
        } catch (Exception rollbackError) {
          throw new AggregateException(
              "The reminder schedule could not be saved or restored. Reopen Settings to retry.",
              updateError, rollbackError);
        }
        throw;
      }
    });
  }

  /// <summary>
  /// Sends a current summary without a login/window and skips recorded daily deliveries.
  /// </summary>
  internal bool RunScheduled(Action<string, string> notify) {
    if (!File.Exists(_settingsPath)) {
      return false;
    }

    // A separate process may be changing settings or delivering the same scheduled reminder.
    // The exclusive lock keeps configuration reads, delivery, and the daily marker together.
    using FileStream settingsLock = AcquireLock();
    BackgroundReminderSettings settings = ReadSettings();
    DateTime now = _now();
    if (!settings.Enabled || now.TimeOfDay < settings.DailyTime ||
        settings.LastSentDate?.Date == now.Date) {
      return false;
    }

    string? message = _buildMessage(settings.Username!);
    if (string.IsNullOrWhiteSpace(message)) {
      return false;
    }

    notify("Workshop reminders", message);
    WriteSettings(settings with { LastSentDate = now.Date });
    return true;
  }

  /// <summary>Rejects corrupt configuration before it can schedule or select an account.</summary>
  private static void Validate(BackgroundReminderSettings settings) {
    if (settings.Hour is < 0 or > 23 || settings.Minute is < 0 or > 59 ||
        (settings.Enabled && string.IsNullOrWhiteSpace(settings.Username))) {
      throw new InvalidDataException("The reminder settings contain invalid values.");
    }
  }

  /// <summary>
  /// Prevents a settings operation from being saved after sign-out/account switching.
  /// </summary>
  private void EnsureAccount(string username) {
    if (string.IsNullOrWhiteSpace(username) ||
        !string.Equals(username, _currentUsername(), StringComparison.Ordinal)) {
      throw new InvalidOperationException("Sign in again and reopen Settings.");
    }
  }

  /// <summary>
  /// Serializes scheduled launches and explicit settings changes across app processes.
  /// </summary>
  private FileStream AcquireLock() {
    return new FileStream(_settingsPath + ".lock", FileMode.OpenOrCreate,
        FileAccess.ReadWrite, FileShare.None);
  }

  /// <summary>
  /// Replaces only the reminder configuration after flushing a complete temporary file.
  /// </summary>
  private void WriteSettings(BackgroundReminderSettings settings) {
    string temporaryPath = _settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try {
      using (FileStream stream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write)) {
        JsonSerializer.Serialize(stream, settings);
        stream.Flush(true);
      }
      File.Move(temporaryPath, _settingsPath, overwrite: true);
    } finally {
      File.Delete(temporaryPath);
    }
  }

  /// <summary>
  /// Reads current account data using the same summaries as the existing login reminders.
  /// </summary>
  private static string? BuildMessage(string username) {
    AccountStore store = new();
    string? tasks = MaintenanceReminderService.BuildLoginReminder(store.LoadTasks(username));
    string? renovations =
        MaintenanceReminderService.BuildRenovationReminder(store.LoadRenovations(username));
    string[] parts = new[] { tasks, renovations }.OfType<string>().ToArray();
    return parts.Length == 0 ? null : string.Join("\n", parts);
  }
}
