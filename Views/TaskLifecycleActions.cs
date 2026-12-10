using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI;

/// <summary>Distinguishes reversible archiving from permanent task removal.</summary>
internal enum TaskLifecycleAction { Archive, Restore, Delete }

/// <summary>A successful action; a null saved task means it was permanently deleted.</summary>
internal sealed record TaskLifecycleResult(TaskRecord? SavedTask);

/// <summary>Shares account checks, delete confirmation, and errors between task views.</summary>
internal static class TaskLifecycleActions {
  /// <summary>Applies one action to the captured task, returning null on cancellation.</summary>
  internal static async Task<TaskLifecycleResult?> TryExecuteAsync(
      Page page, string? ownerUsername, TaskRecord original, TaskLifecycleAction action) {
    // BEFORE: There were no task archive/restore/delete actions in either task view.
    // WHY: Completed tasks had no way to leave the workbench without changing their status.
    // AFTER: Archive preserves a record, Restore returns it, and Delete removes it permanently.
    if (action == TaskLifecycleAction.Delete && !await page.DisplayAlert(
        "Delete task permanently?",
        $"Delete \"{original.Name}\"? It will not go to the archive. " +
        "Other recurring occurrences will remain.", "Delete permanently", "Cancel")) {
      return null;
    }

    try {
      // Recheck after the confirmation: a session change must never target another account.
      string? currentUsername = UserSession.CurrentAccount?.GetAccountUserName();
      if (currentUsername is null || !string.Equals(
          ownerUsername, currentUsername, StringComparison.Ordinal)) {
        throw new InvalidOperationException("Sign in again and reopen this task.");
      }

      AccountStore store = new();
      if (action == TaskLifecycleAction.Delete) {
        store.DeleteTask(currentUsername, original);
        return new TaskLifecycleResult(null);
      }

      TaskRecord saved = store.SetTaskArchived(
          currentUsername, original, action == TaskLifecycleAction.Archive);
      return new TaskLifecycleResult(saved);
    } catch (Exception ex) when (
        ex is IOException or UnauthorizedAccessException or InvalidDataException or
        InvalidOperationException or ArgumentException) {
      System.Diagnostics.Debug.WriteLine($"Unable to change task disposition: {ex}");
      await page.DisplayAlert("Task not changed",
          "The task could not be changed. Reopen it from the list and try again.", "OK");
      return null;
    }
  }
}
