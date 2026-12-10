using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI.Services;

// BEFORE:
// internal class Recurrence
// {
// }
// WHY: Repeat was stored as metadata but completing a repeating task created no next job.
// AFTER: Calculate the next anchored occurrence; AccountStore saves it with completion atomically.
/// <summary>
/// Calculates one future occurrence without changing the completed task or storage.
/// </summary>
internal static class Recurrence {
  /// <summary>Identifies schedules that generate another task after completion.</summary>
  internal static bool Repeats(Frequency frequency) {
    return frequency is Frequency.Weekly or Frequency.Monthly or Frequency.Quarterly or
        Frequency.Seasonally or Frequency.Annually;
  }

  /// <summary>
  /// Creates the first scheduled occurrence after both today and the current due date.
  /// Calendar intervals retain the original day so short months do not cause date drift.
  /// </summary>
  internal static TaskRecord? CreateNext(TaskRecord completed, DateTime today) {
    ArgumentNullException.ThrowIfNull(completed);
    if (!Repeats(completed.Repeat)) {
      return null;
    }

    DateTime anchor = (completed.ScheduleAnchor ?? completed.DueDate).Date;
    DateTime cutoff = completed.DueDate.Date > today.Date ? completed.DueDate.Date : today.Date;
    try {
      int nextIndex = checked(completed.Occurrence + 1);
      if (completed.Repeat == Frequency.Weekly) {
        int elapsedWeeks = Math.Max(0, (cutoff - anchor).Days / 7);
        nextIndex = Math.Max(nextIndex, checked(elapsedWeeks + 1));
      } else {
        int monthsPerOccurrence = MonthsPerOccurrence(completed.Repeat);
        int elapsedMonths = Math.Max(0,
            (cutoff.Year - anchor.Year) * 12 + cutoff.Month - anchor.Month);
        nextIndex = Math.Max(nextIndex, elapsedMonths / monthsPerOccurrence);
      }

      DateTime nextDate = DateAt(anchor, completed.Repeat, nextIndex);
      while (nextDate <= cutoff) {
        nextIndex = checked(nextIndex + 1);
        nextDate = DateAt(anchor, completed.Repeat, nextIndex);
      }

      return completed with {
        Id = Guid.NewGuid(),
        DueDate = nextDate,
        Status = Status.Pending,
        ScheduleAnchor = anchor,
        Occurrence = nextIndex,
        PreviousOccurrenceId = completed.Id,
        NextOccurrenceId = null,
        CompletedAt = null,
        IsArchived = false
      };
    } catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException) {
      throw new InvalidOperationException(
          "The next repeat date is outside the supported calendar. " +
          "Change the repeat setting before completing this task.", ex);
    }
  }

  /// <summary>Returns the month interval for each supported calendar-based schedule.</summary>
  private static int MonthsPerOccurrence(Frequency frequency) {
    return frequency switch {
      Frequency.Monthly => 1,
      Frequency.Quarterly or Frequency.Seasonally => 3,
      Frequency.Annually => 12,
      _ => throw new ArgumentOutOfRangeException(nameof(frequency))
    };
  }

  /// <summary>
  /// Computes each date directly from the original anchor rather than the previous date.
  /// </summary>
  private static DateTime DateAt(DateTime anchor, Frequency frequency, int occurrence) {
    return frequency == Frequency.Weekly
        ? anchor.AddDays(checked(7L * occurrence))
        : anchor.AddMonths(checked(MonthsPerOccurrence(frequency) * occurrence));
  }
}
