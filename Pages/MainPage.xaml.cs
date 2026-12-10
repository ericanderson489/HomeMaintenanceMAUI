using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI {
  /// <summary>Validates credentials and opens one authenticated workshop session.</summary>
  public partial class MainPage : ContentPage {
    /// <summary>Keeps one sign-in operation active through its dialogs and navigation.</summary>
    private bool _isHandlingLogin;
    /// <summary>Prevents competing registration navigation while sign-in is idle.</summary>
    private bool _isOpeningRegistration;

    /// <summary>Creates the existing sign-in controls.</summary>
    public MainPage() {
      InitializeComponent();
    }

    /// <summary>Opens registration once while no sign-in operation is pending.</summary>
    private async void OnCreateAccountClicked(object sender, EventArgs e) {
      // BEFORE: await Shell.Current.GoToAsync(nameof(CreateAccountPage));
      // WHY: Repeated clicks could queue navigation while another account action was pending.
      // AFTER: Allow only one visible-page account action, and contain navigation failures.
      if (_isOpeningRegistration || _isHandlingLogin || Shell.Current.CurrentPage != this) {
        return;
      }
      _isOpeningRegistration = true;
      try {
        await Shell.Current.GoToAsync(nameof(CreateAccountPage));
      } catch (Exception ex) {
        System.Diagnostics.Debug.WriteLine($"Registration navigation failed: {ex.GetType().Name}");
        if (Shell.Current.CurrentPage == this) {
          await DisplayAlert("Navigation Error", "Unable to open account registration.", "OK");
        }
      } finally {
        _isOpeningRegistration = false;
      }
    }

    /// <summary>Authenticates the requested account and prevents duplicate dashboards.</summary>
    private async void OnLoginClicked(object sender, EventArgs e) {
      // BEFORE: string username = UsernameEntry.Text?.Trim() ?? "";
      // WHY: The handler had no in-flight guard; two clicks showed two success dialogs and
      // each executed await Shell.Current.GoToAsync(nameof(DashboardPage));.
      // AFTER: Hold one operation through validation, dialogs, navigation, and notification.
      if (_isHandlingLogin || _isOpeningRegistration || Shell.Current.CurrentPage != this) {
        return;
      }
      _isHandlingLogin = true;
      Account? previousSession = UserSession.CurrentAccount;
      try {
        string username = UsernameEntry.Text?.Trim() ?? "";
        string password = PasswordEntry.Text ?? "";
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) {
          await DisplayAlert("Missing Information", "Please enter your username and password.",
              "OK");
          return;
        }

        AccountStore accountStore = new();
        // BEFORE:
        // List<Account> accounts = accountStore.LoadAccounts();
        // Account? account = accounts.FirstOrDefault(a =>
        //     string.Equals(a.GetAccountUserName(), username, StringComparison.OrdinalIgnoreCase));
        // WHY: Loading every account let an unrelated damaged file block a healthy sign-in.
        // AFTER: Read the requested normalized account file and report its own storage errors.
        Account? account = accountStore.LoadAccount(username);
        if (account is null || !account.VerifyPassword(password)) {
          await DisplayAlert("Login Failed", "Incorrect username or password.", "OK");
          return;
        }

        await DisplayAlert("Login Successful", $"Welcome back, {account.GetAccountFirstName()}!",
            "OK");
        // BEFORE: UserSession.CurrentAccount = account;
        // WHY: A pending success dialog must not overwrite a session/page changed elsewhere.
        // AFTER: Publish only from the same visible sign-in page and captured session.
        if (Shell.Current.CurrentPage != this ||
            !ReferenceEquals(UserSession.CurrentAccount, previousSession)) {
          return;
        }
        UserSession.CurrentAccount = account;
        try {
          await Shell.Current.GoToAsync(nameof(DashboardPage));
        } catch {
          // BEFORE: A navigation failure left UserSession.CurrentAccount = account in place.
          // AFTER: Restore only the session this operation set, then report the failure below.
          if (ReferenceEquals(UserSession.CurrentAccount, account)) {
            UserSession.CurrentAccount = previousSession;
          }
          throw;
        }

#if WINDOWS
        // Keep notification failures separate from a successful sign-in.
        if (ReferenceEquals(UserSession.CurrentAccount, account)) {
          try {
            string? reminder = MaintenanceReminderService.BuildLoginReminder(
                accountStore.LoadTasks(account.GetAccountUserName()));
            if (reminder is not null) {
              Platforms.Windows.WindowsNotificationService.SendNotification(
                  "Maintenance reminders", reminder);
            }
            string? renovationReminder = MaintenanceReminderService.BuildRenovationReminder(
                accountStore.LoadRenovations(account.GetAccountUserName()));
            if (renovationReminder is not null) {
              Platforms.Windows.WindowsNotificationService.SendNotification(
                  "Renovation updates", renovationReminder);
            }
          } catch (Exception notificationError) {
            System.Diagnostics.Debug.WriteLine(
                $"Unable to display maintenance reminder: {notificationError.GetType().Name}");
          }
        }
#endif
      } catch (InvalidDataException) {
        await ShowLoginErrorAsync("Account Data Error",
            "The saved information for this account is invalid.");
      } catch (IOException) {
        await ShowLoginErrorAsync("Storage Error", "Unable to read account information.");
      } catch (UnauthorizedAccessException) {
        await ShowLoginErrorAsync("Storage Error",
            "The application cannot access its account files.");
      } catch (Exception ex) {
        System.Diagnostics.Debug.WriteLine($"Sign-in failed: {ex.GetType().Name}");
        await ShowLoginErrorAsync("Sign-in Error", "Unable to open the workshop. Please try again.");
      } finally {
        _isHandlingLogin = false;
      }
    }

    /// <summary>Shows a failure only while the sign-in page still owns the operation.</summary>
    private Task ShowLoginErrorAsync(string title, string message) {
      return Shell.Current.CurrentPage == this
          ? DisplayAlert(title, message, "OK") : Task.CompletedTask;
    }
  }
}