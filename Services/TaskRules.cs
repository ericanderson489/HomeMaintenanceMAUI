using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI.Services;

// BEFORE:
// internal class TaskRules
// {
// }
// WHY: Archive/delete and recurrence need the same validation and stale-record protection.
// AFTER: Share the checks without mixing archive flags with permanent deletion or completion.
/// <summary>
/// Validates task records and locates unchanged snapshots for lifecycle operations.
/// </summary>
internal static class TaskRules {
  /// <summary>
  /// Rejects invalid identifiers, text, enums, and recurrence metadata before a write.
  /// </summary>
  internal static void Validate(TaskRecord task) {
    ArgumentNullException.ThrowIfNull(task);
    ArgumentException.ThrowIfNullOrWhiteSpace(task.Name);
    // BEFORE: ArgumentException.ThrowIfNullOrWhiteSpace(task.Name);
    // That was the only task text validation before the identifier/enum checks.
    // WHY: A null description or blank type could be saved and then fail stored-record validation.
    // AFTER: Require a description value (empty is allowed) and a nonblank type. Retain custom
    // historical type strings rather than forcing them into today's category picker choices.
    ArgumentNullException.ThrowIfNull(task.Description);
    ArgumentException.ThrowIfNullOrWhiteSpace(task.Type);
    if (task.Id == Guid.Empty || !Enum.IsDefined(task.Status) || !Enum.IsDefined(task.Repeat) ||
        task.Occurrence < 0 || task.PreviousOccurrenceId == Guid.Empty ||
        task.NextOccurrenceId == Guid.Empty || task.PreviousOccurrenceId == task.Id ||
        task.NextOccurrenceId == task.Id) {
      throw new ArgumentException("The task contains invalid lifecycle information.");
    }
  }

  /// <summary>
  /// Finds exactly one unchanged record before editing, archiving, restoring, or deleting.
  /// </summary>
  internal static int FindUnchanged(IReadOnlyList<TaskRecord> tasks, TaskRecord original) {
    ArgumentNullException.ThrowIfNull(original);
    if (tasks.Any(task => task is null) ||
        tasks.Select(task => task.Id).Distinct().Count() != tasks.Count) {
      throw new InvalidDataException("The account contains null tasks or duplicate task IDs.");
    }

    int index = -1;
    for (int i = 0; i < tasks.Count; i++) {
      if (tasks[i].Id == original.Id) {
        index = i;
        break;
      }
    }

    if (index < 0 || tasks[index] != original) {
      throw new InvalidOperationException(
          "This task was changed or removed. Reopen it from the task list before editing.");
    }
    return index;
  }
}
