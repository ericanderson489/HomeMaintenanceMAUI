using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI.Platforms.Windows;

/// <summary>
/// Uses Windows Task Scheduler with the current user's interactive, non-elevated token.
/// </summary>
internal sealed class WindowsBackgroundReminderScheduler : IBackgroundReminderScheduler {
  private const string TaskPrefix = "BreachlessBungalow.DailyReminders.";
  private readonly string _executablePath;
  private readonly string _userSid;

  /// <summary>
  /// Captures the installed executable and current Windows user without registering anything.
  /// </summary>
  // BEFORE: internal WindowsBackgroundReminderScheduler() {
  // WHY: AddSingleton<IBackgroundReminderScheduler, WindowsBackgroundReminderScheduler>()
  // searches public constructors. The internal constructor made Settings fail during resolution.
  // AFTER: Expose this constructor to dependency injection; construction still registers nothing.
  public WindowsBackgroundReminderScheduler() {
    _executablePath = Environment.ProcessPath
        ?? throw new InvalidOperationException("The application executable is unavailable.");
    _userSid = WindowsIdentity.GetCurrent().User?.Value
        ?? throw new InvalidOperationException("The current Windows user is unavailable.");
  }

  /// <inheritdoc />
  public bool IsSupported => true;

  /// <inheritdoc />
  public void Apply(BackgroundReminderSettings settings) {
    WithTaskFolder(folder => {
      string taskName = TaskPrefix + _userSid;
      if (settings.Enabled) {
        string xml = BuildTaskXml(_executablePath, _userSid, settings.DailyTime, DateTime.Today);
        object task = folder.RegisterTask(taskName, xml, 6, _userSid, null, 3, null);
        Release(task);
      } else {
        try {
          folder.DeleteTask(taskName, 0);
        } catch (Exception ex) when ((uint)ex.HResult == 0x80070002) {
          // Disabling an already-absent schedule is a successful no-op.
        }
      }
      return true;
    });
  }

  /// <inheritdoc />
  public bool IsRegistered(BackgroundReminderSettings settings) {
    if (!settings.Enabled) {
      return false;
    }
    return WithTaskFolder(folder => {
      object? task = null;
      try {
        task = folder.GetTask(TaskPrefix + _userSid);
        dynamic registered = task;
        return (bool)registered.Enabled && MatchesTaskXml((string)registered.Xml,
            _executablePath, _userSid, settings.DailyTime);
      } catch (Exception ex) when ((uint)ex.HResult == 0x80070002) {
        return false;
      } finally {
        Release(task);
      }
    });
  }

  /// <summary>Builds XML with escaped paths, a daily local time, and no stored password.</summary>
  internal static string BuildTaskXml(string executablePath, string userSid,
      TimeSpan time, DateTime today) {
    if (time < TimeSpan.Zero || time >= TimeSpan.FromDays(1)) {
      throw new ArgumentOutOfRangeException(nameof(time));
    }
    XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    XElement Element(string name, object content) => new(ns + name, content);
    XElement task = new(ns + "Task", new XAttribute("version", "1.2"),
        Element("RegistrationInfo", Element("Description",
            "Daily Workshop reminders for the account enabled in app Settings.")),
        Element("Triggers", Element("CalendarTrigger", new object[] {
          Element("StartBoundary", today.Date.Add(time).ToString("yyyy-MM-dd'T'HH:mm:ss",
              CultureInfo.InvariantCulture)),
          Element("Enabled", true), Element("ScheduleByDay", Element("DaysInterval", 1))
        })),
        Element("Principals", new XElement(ns + "Principal", new XAttribute("id", "User"),
            Element("UserId", userSid), Element("LogonType", "InteractiveToken"),
            Element("RunLevel", "LeastPrivilege"))),
        Element("Settings", new object[] {
          Element("MultipleInstancesPolicy", "IgnoreNew"),
          Element("DisallowStartIfOnBatteries", false),
          Element("StopIfGoingOnBatteries", false),
          Element("StartWhenAvailable", true), Element("Enabled", true),
          Element("WakeToRun", false), Element("ExecutionTimeLimit", "PT2M")
        }),
        new XElement(ns + "Actions", new XAttribute("Context", "User"),
            Element("Exec", new object[] {
              Element("Command", executablePath),
              Element("Arguments", BackgroundReminderService.LaunchArgument),
              Element("WorkingDirectory", Path.GetDirectoryName(executablePath) ?? "")
            })));
    return task.ToString();
  }

  /// <summary>
  /// Detects missing/outdated schedules instead of reporting a stale config as enabled.
  /// </summary>
  internal static bool MatchesTaskXml(string xml, string executablePath,
      string userSid, TimeSpan time) {
    XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    XElement task = XElement.Parse(xml);
    XElement? trigger = task.Element(ns + "Triggers")?.Element(ns + "CalendarTrigger");
    XElement? principal = task.Element(ns + "Principals")?.Element(ns + "Principal");
    XElement? action = task.Element(ns + "Actions")?.Element(ns + "Exec");
    return DateTime.TryParse((string?)trigger?.Element(ns + "StartBoundary"),
            CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime start) &&
        start.TimeOfDay == time && (string?)trigger?.Element(ns + "Enabled") != "false" &&
        (string?)trigger?.Element(ns + "ScheduleByDay")?.Element(ns + "DaysInterval") == "1" &&
        (string?)principal?.Element(ns + "UserId") == userSid &&
        (string?)principal?.Element(ns + "LogonType") == "InteractiveToken" &&
        (string?)principal?.Element(ns + "RunLevel") == "LeastPrivilege" &&
        string.Equals((string?)action?.Element(ns + "Command"), executablePath,
            StringComparison.OrdinalIgnoreCase) &&
        (string?)action?.Element(ns + "Arguments") == BackgroundReminderService.LaunchArgument;
  }

  /// <summary>
  /// Opens the user's scheduler connection for one operation and releases COM objects.
  /// </summary>
  private static bool WithTaskFolder(Func<dynamic, bool> action) {
    object? service = null;
    object? folder = null;
    try {
      Type type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
      service = Activator.CreateInstance(type)!;
      dynamic scheduler = service;
      scheduler.Connect();
      folder = scheduler.GetFolder("\\");
      return action(folder);
    } finally {
      Release(folder);
      Release(service);
    }
  }

  /// <summary>Releases only owned COM wrappers after the scheduler operation completes.</summary>
  private static void Release(object? instance) {
    if (instance is not null && Marshal.IsComObject(instance)) {
      Marshal.FinalReleaseComObject(instance);
    }
  }
}
