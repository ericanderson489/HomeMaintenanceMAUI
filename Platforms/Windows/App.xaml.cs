using Microsoft.UI.Xaml;
using Microsoft.Windows.AppNotifications;
using HomeMaintenanceMAUI.Services;
using HomeMaintenanceMAUI.Platforms.Windows;

namespace HomeMaintenanceMAUI.WinUI;

/// <summary>Starts the normal workshop or the explicitly scheduled headless reminder run.</summary>
public partial class App : MauiWinUIApplication {
  /// <summary>Initializes the native Windows application resources.</summary>
  public App() {
    InitializeComponent();
  }

  /// <summary>Allows normal startup even if Windows notification registration is unavailable.</summary>
  protected override void OnLaunched(LaunchActivatedEventArgs args) {
    bool background = Environment.GetCommandLineArgs()
        .Contains(BackgroundReminderService.LaunchArgument, StringComparer.Ordinal);
    if (background) {
      RunBackgroundReminders();
      return;
    }

    // BEFORE (normal launch, without a normal-launch error boundary):
    // var manager = AppNotificationManager.Default;
    // manager.NotificationInvoked += OnNotificationInvoked;
    // manager.Register();
    // registered = true;
    // base.OnLaunched(args);
    // WHY: A notification-manager or Register failure stopped the entire app before sign-in.
    // AFTER: Treat notifications as optional for the normal window, then always start MAUI.
    try {
      var manager = AppNotificationManager.Default;
      manager.NotificationInvoked += OnNotificationInvoked;
      manager.Register();
    } catch (Exception ex) {
      System.Diagnostics.Debug.WriteLine($"Notifications unavailable: {ex.GetType().Name}");
    }
    base.OnLaunched(args);
  }

  /// <summary>Runs only eligible reminders, records failures, and exits without opening a window.</summary>
  private void RunBackgroundReminders() {
    // BEFORE: var manager = AppNotificationManager.Default; preceded the launch try block.
    // WHY: Manager-construction errors could escape even for a disabled/empty background run.
    // AFTER: Resolve/register only inside an eligible delivery, preserving failure exit code
    // and the service's rule that a failed notification does not consume the daily marker.
    AppNotificationManager? manager = null;
    bool registered = false;
    try {
      BackgroundReminderService.Create(new WindowsBackgroundReminderScheduler())
          .RunScheduled((title, message) => {
            manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnNotificationInvoked;
            manager.Register();
            registered = true;
            WindowsNotificationService.SendNotification(title, message);
          });
    } catch (Exception ex) {
      System.Diagnostics.Debug.WriteLine($"Scheduled reminder failed: {ex.GetType().Name}");
      Environment.ExitCode = 1;
    } finally {
      try {
        if (registered) {
          manager!.Unregister();
        }
      } catch (Exception ex) {
        System.Diagnostics.Debug.WriteLine($"Reminder cleanup failed: {ex.GetType().Name}");
      } finally {
        Exit();
      }
    }
  }

  /// <summary>Observes notification activation without navigating from its background thread.</summary>
  private static void OnNotificationInvoked(
      AppNotificationManager sender, AppNotificationActivatedEventArgs args) {
    System.Diagnostics.Debug.WriteLine($"Windows notification clicked: {args.Argument}");
  }

  /// <summary>Uses the shared production dependency registrations for normal MAUI startup.</summary>
  protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}