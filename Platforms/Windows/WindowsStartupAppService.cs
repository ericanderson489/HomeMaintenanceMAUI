using Microsoft.Win32;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI.Platforms.Windows;

/// <summary>Reads and updates this executable's Windows sign-in startup entry.</summary>
public sealed class WindowsStartupAppService : IStartupAppService {
  private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
  private const string AppName = "HomeMaintenanceMAUI";

  /// <summary>Reports enabled only when the stored command launches this executable alone.</summary>
  public bool IsEnabled {
    get {
      try {
        using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        // BEFORE: return runKey?.GetValue(AppName) is string;
        // WHY: Any string, including a removed build or a command with unrelated arguments,
        // made Settings claim that the current app would start with Windows.
        // AFTER: Match the exact quoted command we write; ignore path casing and surrounding
        // command whitespace, but never accept a path prefix or extra command arguments.
        return runKey?.GetValue(AppName) is string command &&
            string.Equals(command.Trim(), GetStartupCommand(), StringComparison.OrdinalIgnoreCase);
      } catch (Exception) {
        return false;
      }
    }
  }

  /// <summary>Enables or removes the current-user entry and verifies the resulting state.</summary>
  public bool SetEnabled(bool enabled) {
    try {
      using RegistryKey runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath);
      if (enabled) {
        // BEFORE:
        // string executablePath = Process.GetCurrentProcess().MainModule?.FileName
        //     ?? throw new InvalidOperationException("The application executable path is unavailable.");
        // runKey.SetValue(AppName, $"\"{executablePath}\"");
        // AFTER: Share the same quoted executable command between writing and checking it.
        runKey.SetValue(AppName, GetStartupCommand());
      } else {
        runKey.DeleteValue(AppName, throwOnMissingValue: false);
      }
      return IsEnabled == enabled;
    } catch (Exception) {
      return false;
    }
  }

  /// <summary>Quotes the current executable without adding arguments or opening a process handle.</summary>
  private static string GetStartupCommand() {
    string executablePath = Environment.ProcessPath
        ?? throw new InvalidOperationException("The application executable path is unavailable.");
    return $"\"{executablePath}\"";
  }
}