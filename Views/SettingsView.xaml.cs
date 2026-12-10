using HomeMaintenanceMAUI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace HomeMaintenanceMAUI {
  /// <summary>Shows appearance controls and the Windows-startup setting.</summary>
  public partial class SettingsView : ContentView {
    /// <summary>Prevents a displayed preference refresh from saving it again.</summary>
    private bool _isShowingTheme;
    private IStartupAppService? _startupAppService;
    /// <summary>Holds the explicitly loaded reminder revision for conflict-safe saving.</summary>
    private BackgroundReminderSettings _reminderSettings = new();
    private BackgroundReminderService? _reminderService;
    private bool _isSavingReminders;
    private bool _isLoadingReminders;

    /// <summary>Loads the settings controls and observes the theme while the view is loaded.</summary>
    public SettingsView() {
      InitializeComponent();
      Loaded += OnSettingsLoaded;
      Unloaded += OnSettingsUnloaded;
    }

    /// <summary>Displays the saved theme and starts observing appearance changes.</summary>
    private async void OnSettingsLoaded(object? sender, EventArgs e) {
      WorkshopTheme.Initialize();
      WorkshopTheme.ThemeChanged -= OnThemeChanged;
      WorkshopTheme.ThemeChanged += OnThemeChanged;
      ShowTheme();
      ShowStartupSetting();
      // BEFORE: OnSettingsLoaded ended after ShowStartupSetting();
      // AFTER: Display the saved reminder opt-in/time without registering any Windows task.
      await ShowReminderSettingsAsync();
    }

    /// <summary>Releases the preference observer when the settings view leaves the window.</summary>
    private void OnSettingsUnloaded(object? sender, EventArgs e) {
      WorkshopTheme.ThemeChanged -= OnThemeChanged;
    }

    /// <summary>Keeps the switch synchronized when another GUI surface changes appearance.</summary>
    private void OnThemeChanged(object? sender, EventArgs e) {
      ShowTheme();
    }

    /// <summary>Updates the switch without treating a theme refresh as a user request.</summary>
    private void ShowTheme() {
      _isShowingTheme = true;
      try {
        DarkModeSwitch.IsToggled = WorkshopTheme.IsDarkMode;
      } finally {
        _isShowingTheme = false;
      }
    }

    /// <summary>Applies and saves only the explicitly selected appearance preference.</summary>
    private void OnDarkModeToggled(object? sender, ToggledEventArgs e) {
      if (!_isShowingTheme) {
        WorkshopTheme.SetDarkMode(e.Value);
      }
    }

    private void ShowStartupSetting() {
      _startupAppService = Application.Current?.Handler?.MauiContext?.Services
        .GetService<IStartupAppService>();

      if (_startupAppService is null) {
        WindowsStartupButton.IsEnabled = false;
        WindowsStartupStatusLabel.Text = "Windows startup is unavailable on this platform.";
        return;
      }

      WindowsStartupButton.IsEnabled = _startupAppService is not UnsupportedStartupAppService;
      WindowsStartupButton.Text = _startupAppService.IsEnabled
        ? "Disable Windows startup"
        : "Allow Windows startup";
      WindowsStartupStatusLabel.Text = _startupAppService is UnsupportedStartupAppService
        ? "Windows startup is unavailable on this platform."
        : _startupAppService.IsEnabled
          ? "The app will open when you sign in to Windows."
          : "Windows startup is disabled.";
    }

    private void OnWindowsStartupClicked(object? sender, EventArgs e) {
      if (_startupAppService is null) {
        ShowStartupSetting();
        return;
      }

      bool enabled = !_startupAppService.IsEnabled;
      if (!_startupAppService.SetEnabled(enabled)) {
        WindowsStartupStatusLabel.Text = "Windows startup could not be updated.";
        return;
      }

      ShowStartupSetting();
    }

    /// <summary>
    /// Displays persisted reminders and detects a missing/moved Windows schedule.
    /// </summary>
    private async Task ShowReminderSettingsAsync() {
      if (_isLoadingReminders) {
        return;
      }
      SetReminderControlsEnabled(false);
      ReloadReminderSettingsButton.IsEnabled = false;

      _isLoadingReminders = true;
      try {
        // BEFORE (outside this try block):
        // _reminderService = Application.Current?.Handler?.MauiContext?.Services
        //     .GetService<BackgroundReminderService>();
        // WHY: Service-construction errors escaped the async Loaded handler and crashed the app.
        // AFTER: Resolve inside the existing error boundary, clear any old service, and leave
        // Reload available on failure so a dependency problem does not terminate Settings.
        _reminderService = null;
        _reminderService = Application.Current?.Handler?.MauiContext?.Services
            .GetService<BackgroundReminderService>();
        if (_reminderService is null || !_reminderService.IsSupported) {
          DailyReminderStatusLabel.Text = "Closed-app reminders are available on Windows.";
          return;
        }

        _reminderSettings = _reminderService.ReadSettings();
        DailyRemindersSwitch.IsToggled = _reminderSettings.Enabled;
        DailyReminderTimePicker.Time = _reminderSettings.DailyTime;
        bool registered = await _reminderService.IsRegisteredAsync(_reminderSettings);
        DailyReminderStatusLabel.Text = !_reminderSettings.Enabled
            ? "Daily reminders are disabled."
            : registered
                ? $"Daily at {DateTime.Today.Add(_reminderSettings.DailyTime):t} " +
                    $"for {_reminderSettings.Username}."
                : "The Windows schedule is missing or outdated. Save these settings to repair it.";
        SetReminderControlsEnabled(!_isSavingReminders && UserSession.CurrentAccount is not null);
      } catch (Exception ex) {
        System.Diagnostics.Debug.WriteLine($"Reminder settings unavailable: {ex.GetType().Name}");
        DailyReminderStatusLabel.Text = "Reminder settings could not be read. Use Reload to retry.";
      } finally {
        _isLoadingReminders = false;
        ReloadReminderSettingsButton.IsEnabled = !_isSavingReminders;
      }
    }

    /// <summary>
    /// Retries a failed read/scheduler check without relying on another Loaded event.
    /// </summary>
    private async void OnReloadReminderSettingsClicked(object? sender, EventArgs e) {
      if (!_isSavingReminders) {
        await ShowReminderSettingsAsync();
      }
    }

    /// <summary>
    /// Applies the displayed opt-in/time only after an explicit Save button press.
    /// </summary>
    private async void OnSaveReminderSettingsClicked(object? sender, EventArgs e) {
      if (_isSavingReminders || _reminderService is null || !_reminderService.IsSupported) {
        return;
      }
      string? username = UserSession.CurrentAccount?.GetAccountUserName();
      if (username is null) {
        DailyReminderStatusLabel.Text = "Sign in and reopen Settings before saving reminders.";
        return;
      }

      _isSavingReminders = true;
      SetReminderControlsEnabled(false);
      ReloadReminderSettingsButton.IsEnabled = false;
      try {
        _reminderSettings = await _reminderService.SaveAsync(_reminderSettings, username,
            DailyRemindersSwitch.IsToggled, DailyReminderTimePicker.Time);
      } catch (Exception ex) {
        System.Diagnostics.Debug.WriteLine($"Reminder settings not saved: {ex.GetType().Name}");
        await Shell.Current.DisplayAlert("Reminders not saved",
            "Windows could not update the reminder schedule. " +
            "The saved settings will be reloaded; please try again.", "OK");
      } finally {
        _isSavingReminders = false;
        await ShowReminderSettingsAsync();
      }
    }

    /// <summary>
    /// Prevents conflicting changes while settings or the Windows schedule are loading.
    /// </summary>
    private void SetReminderControlsEnabled(bool enabled) {
      DailyRemindersSwitch.IsEnabled = enabled;
      DailyReminderTimePicker.IsEnabled = enabled;
      SaveReminderSettingsButton.IsEnabled = enabled;
    }
  }
}
