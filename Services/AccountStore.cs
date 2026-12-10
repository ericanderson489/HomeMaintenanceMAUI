using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI.Services;
// Saves and loads user accounts as JSON files.
// Each account is stored in its own file.
internal sealed class AccountStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };
    // The directory where account files are stored.
    private readonly string directoryPath;
    // Creates a new account store.
    public AccountStore()
    {
        // MAUI provides a writable, app-specific storage directory.
        directoryPath = Path.Combine(
            FileSystem.AppDataDirectory,
            "Accounts");
    }
    // Creates a filename from the username.
    // The SHA-256 hash avoids unsafe filename characters.
    // This is NOT password hashing.
    private string GetAccountPath(string username)
    {   // Normalize the username to avoid case sensitivity and whitespace issues.
        string normalized = username.Trim().ToUpperInvariant();
        // Hash the normalized username using SHA-256.
        // We do this because usernames may contain characters that are not safe for filenames.
        byte[] bytes = Encoding.UTF8.GetBytes(normalized);
        byte[] hash = SHA256.HashData(bytes);
        // Convert the hash to a hexadecimal string and append the .json extension.
        string filename = Convert.ToHexString(hash) + ".json";
        // Combine the directory path and filename to get the full path.
        return Path.Combine(directoryPath, filename);
    }
  /// <summary>Loads healthy accounts without changing or deleting damaged sibling files.</summary>
  public List<Account> LoadAccounts() {
    List<Account> accounts = new();
    if (!Directory.Exists(directoryPath)) {
      return accounts;
    }
    foreach (string path in Directory.EnumerateFiles(directoryPath, "*.json")) {
      // BEFORE: AccountRecord record = ReadAccount(path);
      //         accounts.Add(Account.Restore(record));
      // WHY: One invalid sibling escaped this loop and prevented every healthy account loading.
      // AFTER: Validate each file independently. Skip only unreadable/invalid files; keep their
      // original bytes for recovery. Loading one requested account still reports its own error.
      try {
        AccountRecord record = ReadAccount(path);
        ValidateAccountFilename(path, record);
        accounts.Add(Account.Restore(record));
      } catch (Exception ex) when (
          ex is InvalidDataException or IOException or UnauthorizedAccessException) {
        System.Diagnostics.Debug.WriteLine($"Skipped unreadable account file: {ex.GetType().Name}");
      }
    }
    return accounts;
  }

  /// <summary>Loads a requested account; returns null only when its file is missing.</summary>
  public Account? LoadAccount(string username) {
    // BEFORE: Login used LoadAccounts() and searched all reconstructed accounts.
    // AFTER: Resolve the same normalized filename as CreateAccount. A damaged other account
    // cannot block this login, while a damaged requested account is never treated as absent.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    string path = GetAccountPath(username);
    try {
      AccountRecord record = ReadAccount(path);
      ValidateAccountFilename(path, record);
      return Account.Restore(record);
    } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
      return null;
    }
  }

  /// <summary>Checks the normalized username reservation, including damaged existing files.</summary>
  public bool AccountExists(string username) {
    // BEFORE: Registration enumerated accounts and compared display usernames.
    // AFTER: Check the exact normalized destination used by creation, without reading siblings.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    return File.Exists(GetAccountPath(username));
  }

  /// <summary>Rejects an account filename belonging to a different username.</summary>
  private void ValidateAccountFilename(string path, AccountRecord record) {
    // BEFORE (inside LoadAccounts only):
    // if (!string.Equals(
    //     Path.GetFullPath(path),
    //     Path.GetFullPath(GetAccountPath(record.UserName)),
    //     StringComparison.OrdinalIgnoreCase)) {
    //   throw new InvalidDataException("An account file has an unexpected filename.");
    // }
    // AFTER: Reuse the same check for enumeration and direct account lookup.
    if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(GetAccountPath(record.UserName)),
        StringComparison.OrdinalIgnoreCase)) {
      throw new InvalidDataException("An account file has an unexpected filename.");
    }
  }
    // Loads the maintenance tasks for a specific account. Login uses this
    // because LoadAccounts() creates Account objects without exposing Tasks.
    public List<TaskRecord> LoadTasks(string username)
    {
        string path = GetAccountPath(username);
        return ReadAccount(path).Tasks.ToList();
    }
  /// <summary>
  /// Loads renovation projects belonging to a specific account.
  /// </summary>
  public List<RenovationRecord> LoadRenovations(string username) {
    ArgumentException.ThrowIfNullOrWhiteSpace(username);

    string path = GetAccountPath(username);

    AccountRecord account = ReadAccount(path);

    return account.Renovations.ToList();
  }
  /// <summary>
  /// Adds a renovation project to an existing account.
  /// </summary>
  public void AddRenovation(
      string username,
      RenovationRecord renovation) {
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    ArgumentNullException.ThrowIfNull(renovation);

    // Validate the project information.
    ArgumentException.ThrowIfNullOrWhiteSpace(renovation.Name);
    // BEFORE: ArgumentException.ThrowIfNullOrWhiteSpace(renovation.Name);
    // WHY: That check alone allowed a null description to make the saved project unreadable.
    // AFTER: Reject a null Description before writing; an empty description is still valid.
    ArgumentNullException.ThrowIfNull(renovation.Description);

    if (renovation.Id == Guid.Empty) {
      throw new ArgumentException(
          "The renovation must have a valid ID.");
    }

    if (!Enum.IsDefined(renovation.Status)) {
      throw new ArgumentException(
          "Invalid renovation status.");
    }

    if (renovation.EstimatedCost < 0 ||
        renovation.ActualCost < 0) {
      throw new ArgumentException(
          "Project costs cannot be negative.");
    }

    if (renovation.TargetCompletionDate.HasValue &&
        renovation.TargetCompletionDate.Value.Date <
        renovation.StartDate.Date) {
      throw new ArgumentException(
          "Completion date cannot precede the start date.");
    }

    string path = GetAccountPath(username);

    // Use the same account lock as maintenance task saves.
    using FileStream writeLock = new(
        path + ".lock",
        FileMode.OpenOrCreate,
        FileAccess.Write,
        FileShare.None);
    renovation = renovation with {
      CompletedAt =
        renovation.Status == RenovationStatus.Completed
            ? DateTime.UtcNow
            : null
    };
    AccountRecord account = ReadAccount(path);

    // BEFORE: Renovation records had no linked tasks or checklist to validate or copy.
    // AFTER: Save independent validated collections while accepting empty legacy values.
    renovation = CopyRenovationAttachments(renovation, account.Tasks, null);

    // Prevent duplicate renovation IDs.
    if (account.Renovations.Any(
        project => project.Id == renovation.Id)) {
      throw new InvalidOperationException(
          "This renovation already exists.");
    }

    if (account.Revision == int.MaxValue) {
      throw new InvalidDataException(
          "The account revision cannot be increased.");
    }

    // Preserve existing account information and tasks.
    AccountRecord updated = account with {
      Revision = account.Revision + 1,
      Renovations = [.. account.Renovations, renovation]
    };

    // Write to a temporary file before replacing
    // the existing account file.
    string tempPath =
        path + "." + Guid.NewGuid().ToString("N") + ".tmp";

    try {
      using (FileStream stream = new(
          tempPath,
          FileMode.CreateNew,
          FileAccess.Write,
          FileShare.None)) {
        JsonSerializer.Serialize(
            stream, updated, JsonOptions);

        stream.Flush(true);
      }

      File.Move(tempPath, path, overwrite: true);
    } finally {
      File.Delete(tempPath);
    }
  }
  /// <summary>
  /// Updates an existing renovation project while preserving its ID.
  /// </summary>
  public RenovationRecord UpdateRenovation(
      string username,
      RenovationRecord original,
      RenovationRecord edited) {
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    ArgumentNullException.ThrowIfNull(original);
    ArgumentNullException.ThrowIfNull(edited);
    ArgumentException.ThrowIfNullOrWhiteSpace(edited.Name);
    // BEFORE: ArgumentException.ThrowIfNullOrWhiteSpace(edited.Name);
    // WHY: That check alone allowed a null description to make the saved project unreadable.
    // AFTER: Match the stored-record validator so an edit cannot save an unreadable project.
    ArgumentNullException.ThrowIfNull(edited.Description);

    // An edited project must retain its original ID.
    if (edited.Id != original.Id) {
      throw new ArgumentException(
          "An edit must keep the original renovation ID.");
    }

    if (!Enum.IsDefined(edited.Status)) {
      throw new ArgumentException(
          "Invalid renovation status.");
    }

    if (edited.EstimatedCost < 0 || edited.ActualCost < 0) {
      throw new ArgumentException(
          "Project costs cannot be negative.");
    }

    if (edited.TargetCompletionDate.HasValue &&
        edited.TargetCompletionDate.Value.Date <
        edited.StartDate.Date) {
      throw new ArgumentException(
          "Completion date cannot precede the start date.");
    }

    string path = GetAccountPath(username);

    // Prevent simultaneous account writes.
    using FileStream writeLock = new(
        path + ".lock",
        FileMode.OpenOrCreate,
        FileAccess.Write,
        FileShare.None);

    AccountRecord account = ReadAccount(path);

    List<RenovationRecord> renovations =
        account.Renovations.ToList();

    // Locate the existing project using its unique ID.
    int index = renovations.FindIndex(
        project => project.Id == original.Id);

    // Prevent overwriting a project that has changed
    // since it was loaded.
    // BEFORE: if (index < 0 || renovations[index] != original) {
    // WHY: Deserialized lists have different references even when their saved values match.
    // AFTER: Compare every scalar and collection value before allowing a project update.
    if (index < 0 || !SameRenovation(renovations[index], original)) {
      throw new InvalidOperationException(
          "This project has changed. Reload it before editing.");
    }

    if (renovations.Count(
        project => project.Id == original.Id) != 1) {
      throw new InvalidDataException(
          "The account contains duplicate renovation IDs.");
    }

    if (account.Revision == int.MaxValue) {
      throw new InvalidDataException(
          "The account revision cannot be increased.");
    }

    // NEW: Validate same-account links and checklist entries before copying the edited values.
    edited = CopyRenovationAttachments(edited, account.Tasks, renovations[index]);

    // Copy the edited values onto the existing record.
    RenovationRecord saved = renovations[index] with {
      Name = edited.Name,
      Description = edited.Description,
      StartDate = edited.StartDate,
      TargetCompletionDate = edited.TargetCompletionDate,
      Status = edited.Status,
      EstimatedCost = edited.EstimatedCost,
      ActualCost = edited.ActualCost,
      IsArchived = edited.IsArchived,
      LinkedTaskIds = edited.LinkedTaskIds,
      Checklist = edited.Checklist,

      // Record when the project was completed.
      // Clear the completion date if it is reopened.
      CompletedAt =
            edited.Status == RenovationStatus.Completed
                ? renovations[index].CompletedAt ?? DateTime.UtcNow
                : null
    };

    // Replace the original record in the collection.
    renovations[index] = saved;

    AccountRecord updated = account with {
      Revision = account.Revision + 1,
      Renovations = renovations
    };

    // Safely replace the existing account file.
    string tempPath =
        path + "." + Guid.NewGuid().ToString("N") + ".tmp";

    try {
      using (FileStream stream = new(
          tempPath,
          FileMode.CreateNew,
          FileAccess.Write,
          FileShare.None)) {
        JsonSerializer.Serialize(
            stream, updated, JsonOptions);

        stream.Flush(true);
      }

      File.Move(tempPath, path, overwrite: true);
    } finally {
      File.Delete(tempPath);
    }

    return saved;
  }
  /// <summary>
  /// Changes the status of an existing renovation.
  /// </summary>
  public RenovationRecord UpdateRenovationStatus(
      string username,
      RenovationRecord original,
      RenovationStatus status) {
    ArgumentNullException.ThrowIfNull(original);

    RenovationRecord edited = original with {
      Status = status
    };

    return UpdateRenovation(
        username, original, edited);
  }
  /// <summary>
  /// Archives or restores an existing renovation.
  /// </summary>
  public RenovationRecord SetRenovationArchived(
      string username,
      RenovationRecord original,
      bool isArchived) {
    ArgumentNullException.ThrowIfNull(original);

    RenovationRecord edited = original with {
      IsArchived = isArchived
    };

    return UpdateRenovation(
        username, original, edited);
  }
  // Method to save a task. Method added 11/11/26
  public void AddTask(string username, TaskRecord task) {
    // BEFORE: AddTask immediately computed GetAccountPath(username) and appended task.
    // WHY: Recurring records require valid identifiers and a stable original schedule anchor.
    // AFTER: Validate before writing and initialize only a missing repeating schedule anchor.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    TaskRules.Validate(task);
    if (Recurrence.Repeats(task.Repeat) && task.ScheduleAnchor is null) {
      task = task with { ScheduleAnchor = task.DueDate.Date };
    }
    string path = GetAccountPath(username);
    // Hold the lock from read through replacement so two app instances
    // can't read the same revision and overwrite each other's changes.
    using FileStream writeLock = new(
        path + ".lock", FileMode.OpenOrCreate,
        FileAccess.Write, FileShare.None);

    AccountRecord account = ReadAccount(path);
    if (account.Tasks.Any(existing => existing is null || existing.Id == task.Id)) {
      throw new InvalidDataException(
          "The account contains a null task or that task already exists.");
    }
    EnsureRevisionCanAdvance(account);
    // Preserve the account details and existing tasks while appending
    // the new task and advancing the revision.
    AccountRecord updated = account with {
      Revision = account.Revision + 1,
      Tasks = [.. account.Tasks, task]
    };
    // Write the updated JSON to a temporary file first. If writing fails,
    // the existing account file is still intact.
    string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try {
      using (FileStream stream = new(
          tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
        JsonSerializer.Serialize(stream, updated, JsonOptions);
        stream.Flush(true);
      }

      File.Move(tempPath, path, overwrite: true);
    } finally {
      File.Delete(tempPath);
    }
  }
  /// <summary>
  /// Replaces one unchanged task by ID and applies an atomic completion/recurrence transition.
  /// </summary>
  /// <param name="username">The account that owns the task.</param>
  /// <param name="original">The snapshot shown when the editor opened.</param>
  /// <param name="edited">The editable values and status submitted by the form.</param>
  /// <returns>The record actually written to the account file.</returns>
  /// <exception cref="InvalidOperationException">
  /// The task was removed or changed after the editor opened.
  /// </exception>
  public TaskRecord UpdateTask(string username, TaskRecord original, TaskRecord edited) {
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    ArgumentNullException.ThrowIfNull(original);
    TaskRules.Validate(edited);
    // NEW: Archive is a separate operation; archived records must be restored before editing.
    if (original.IsArchived) {
      throw new InvalidOperationException("Restore the task before editing it or its status.");
    }
    // BEFORE: No UpdateTask method existed. The only task-save method, AddTask, used:
    // AccountRecord updated = account with {
    //   Revision = account.Revision + 1,
    //   Tasks = [.. account.Tasks, task]
    // };
    // AFTER: AddTask above is unchanged. This new method replaces a matching list slot:
    // tasks[index] = saved;
    // AccountRecord updated = account with {
    //   Revision = account.Revision + 1,
    //   Tasks = tasks
    // };
    // BEFORE: The replacement keeps the same ID, task count, and list order instead of appending.
    // AFTER: Ordinary edits still do this; completing a repeat also appends one future task.
    if (edited.Id != original.Id) {
      throw new ArgumentException("An edit must keep the original task ID.", nameof(edited));
    }

    string path = GetAccountPath(username);
    // NEW: Use the same exclusive lock as AddTask from read through file replacement.
    using FileStream writeLock = new(
        path + ".lock", FileMode.OpenOrCreate,
        FileAccess.Write, FileShare.None);
    AccountRecord account = ReadAccount(path);
    List<TaskRecord> tasks = account.Tasks.ToList();
    // BEFORE:
    // int index = tasks.FindIndex(task => task.Id == original.Id);
    // AFTER: Reject null stored entries before either ID lookup, using the existing
    // InvalidDataException save-error handler without changing the account file:
    // if (tasks.Any(task => task is null)) {
    //   throw new InvalidDataException("The account contains a null task.");
    // }
    // int index = tasks.FindIndex(task => task.Id == original.Id);
    if (tasks.Any(task => task is null)) {
      throw new InvalidDataException("The account contains a null task.");
    }
    int index = tasks.FindIndex(task => task.Id == original.Id);
    if (index < 0 || tasks[index] != original) {
      throw new InvalidOperationException(
          "This task was changed or removed. Reopen it from the task list before editing.");
    }
    if (tasks.Count(task => task.Id == original.Id) != 1) {
      throw new InvalidDataException("The account contains duplicate task IDs.");
    }

    // BEFORE (earlier field-copy documentation):
    // Id, Status, ScheduleAnchor, Occurrence, PreviousOccurrenceId, CompletedAt, and
    // IsArchived retain their stored values; recurrence/completion logic is not changed.
    // AFTER: Preserve identity/archive fields while updating form/status fields here and
    // applying the schedule and successor rules below in the same account transaction.
    TaskRecord saved = tasks[index] with {
      Name = edited.Name,
      Description = edited.Description,
      Type = edited.Type,
      DueDate = edited.DueDate,
      Repeat = edited.Repeat,
      Status = edited.Status,
      CompletedAt = edited.Status == Status.Complete
      ? tasks[index].CompletedAt ?? DateTime.UtcNow
      : null
    };
    // BEFORE: DueDate and Repeat changed, but schedule metadata was always retained unchanged.
    // WHY: A changed interval or due date must become the anchor for the new schedule.
    // AFTER: Reset that schedule's index; retain the generated-successor marker so reopening
    // or editing an already-used occurrence cannot create a duplicate, even after deletion.
    if (saved.DueDate.Date != original.DueDate.Date || saved.Repeat != original.Repeat) {
      saved = saved with { ScheduleAnchor = saved.DueDate.Date, Occurrence = 0 };
    } else if (Recurrence.Repeats(saved.Repeat) && saved.ScheduleAnchor is null) {
      saved = saved with { ScheduleAnchor = saved.DueDate.Date };
    }
    // BEFORE:
    // AccountRecord updated = account with {
    //   Revision = account.Revision + 1,
    //   Tasks = tasks
    // };
    // AFTER: Stop this edit before writing a revision that would wrap below zero:
    // if (account.Revision == int.MaxValue) {
    //   throw new InvalidDataException("The account revision cannot be increased.");
    // }
    // AccountRecord updated = account with {
    //   Revision = account.Revision + 1,
    //   Tasks = tasks
    // };
    if (account.Revision == int.MaxValue) {
      throw new InvalidDataException("The account revision cannot be increased.");
    }
    // BEFORE: tasks[index] = saved; only replaced the completed record; no next task was created.
    // WHY: The chosen repeat frequency did not produce an actionable future occurrence.
    // AFTER: Add at most one pending successor in the same locked write. Keep the completed
    // parent unarchived in its original slot and preserve its durable successor marker.
    saved = AddNextOccurrence(tasks, original, saved, out Guid? newOccurrenceId);
    tasks[index] = saved;

    AccountRecord updated = account with {
      Revision = account.Revision + 1,
      Tasks = tasks,
      Renovations = newOccurrenceId.HasValue
          ? LinkNextOccurrence(account.Renovations, saved.Id, newOccurrenceId.Value)
          : account.Renovations
    };

    // NEW: Match AddTask's temporary-file write so a failed write preserves the old file.
    string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try {
      using (FileStream stream = new(
          tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
        JsonSerializer.Serialize(stream, updated, JsonOptions);
        stream.Flush(true);
      }
      File.Move(tempPath, path, overwrite: true);
    } finally {
      File.Delete(tempPath);
    }
    return saved;
  }
  /// <summary>
  /// Updates the status of an existing task using the
  /// existing task persistence method.
  /// </summary>
  public TaskRecord UpdateTaskStatus(
      string username,
      TaskRecord original,
      Status status) {
    // Validate the account and task.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    ArgumentNullException.ThrowIfNull(original);

    // Ensure the requested status is valid.
    if (!Enum.IsDefined(status)) {
      throw new ArgumentOutOfRangeException(
          nameof(status),
          "Select a supported task status.");
    }

    // Create a copy of the task with its updated status.
    TaskRecord edited = original with {
      Status = status
    };

    // Save the updated task using existing persistence logic.
    return UpdateTask(username, original, edited);
  }
  /// <summary>
  /// Archives or restores one unchanged task without changing its status or schedule.
  /// </summary>
  public TaskRecord SetTaskArchived(string username, TaskRecord original, bool isArchived) {
    // BEFORE: No task archive/restore method existed; IsArchived could only be read by filters.
    // AFTER: Change only the archive flag under the same account lock used by task saves.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    string path = GetAccountPath(username);
    using FileStream writeLock = new(
        path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    AccountRecord account = ReadAccount(path);
    List<TaskRecord> tasks = account.Tasks.ToList();
    int index = TaskRules.FindUnchanged(tasks, original);
    if (tasks[index].IsArchived == isArchived) {
      return tasks[index];
    }

    TaskRecord saved = tasks[index] with { IsArchived = isArchived };
    tasks[index] = saved;
    EnsureRevisionCanAdvance(account);
    WriteAccountAtomically(path, account with { Revision = account.Revision + 1, Tasks = tasks });
    return saved;
  }

  /// <summary>Permanently removes one task and its project links without archiving it.</summary>
  public void DeleteTask(string username, TaskRecord original) {
    // BEFORE: No permanent-delete path existed for maintenance tasks.
    // AFTER: Remove the record, never set IsArchived; keep recurrence markers on surviving tasks
    // so deleting a generated occurrence cannot make its completed parent generate it again.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    string path = GetAccountPath(username);
    using FileStream writeLock = new(
        path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    AccountRecord account = ReadAccount(path);
    List<TaskRecord> tasks = account.Tasks.ToList();
    int index = TaskRules.FindUnchanged(tasks, original);
    tasks.RemoveAt(index);
    List<RenovationRecord> projects = account.Renovations.Select(project =>
        project.LinkedTaskIds?.Contains(original.Id) == true
            ? project with {
              LinkedTaskIds = project.LinkedTaskIds.Where(id => id != original.Id).ToList()
            }
            : project).ToList();
    EnsureRevisionCanAdvance(account);
    WriteAccountAtomically(path, account with {
      Revision = account.Revision + 1, Tasks = tasks, Renovations = projects
    });
  }

  /// <summary>
  /// Permanently removes a project and its checklist while retaining linked tasks.
  /// </summary>
  public void DeleteRenovation(string username, RenovationRecord original) {
    // BEFORE: SetRenovationArchived only hid a project; no permanent deletion was available.
    // AFTER: Remove the project from Renovations. Account.Tasks is left intact.
    ArgumentException.ThrowIfNullOrWhiteSpace(username);
    ArgumentNullException.ThrowIfNull(original);
    string path = GetAccountPath(username);
    using FileStream writeLock = new(
        path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    AccountRecord account = ReadAccount(path);
    List<RenovationRecord> projects = account.Renovations.ToList();
    int index = projects.FindIndex(project => project.Id == original.Id);
    if (index < 0 || !SameRenovation(projects[index], original)) {
      throw new InvalidOperationException("This project has changed. Reload it before deleting.");
    }
    if (projects.Count(project => project.Id == original.Id) != 1) {
      throw new InvalidDataException("The account contains duplicate renovation IDs.");
    }

    projects.RemoveAt(index);
    EnsureRevisionCanAdvance(account);
    WriteAccountAtomically(path, account with {
      Revision = account.Revision + 1, Renovations = projects
    });
  }

  /// <summary>Adds at most one future task on a pending-to-complete transition.</summary>
  private static TaskRecord AddNextOccurrence(List<TaskRecord> tasks, TaskRecord original,
      TaskRecord saved, out Guid? createdId) {
    createdId = null;
    if (original.Status != Status.Pending || saved.Status != Status.Complete ||
        saved.IsArchived || saved.NextOccurrenceId.HasValue || !Recurrence.Repeats(saved.Repeat)) {
      return saved;
    }

    List<TaskRecord> existingChildren = tasks
        .Where(task => task.PreviousOccurrenceId == saved.Id).ToList();
    if (existingChildren.Count > 1) {
      throw new InvalidDataException("This occurrence has more than one saved successor.");
    }
    if (existingChildren.Count == 1) {
      return saved with { NextOccurrenceId = existingChildren[0].Id };
    }

    TaskRecord? next = Recurrence.CreateNext(saved, DateTime.Today);
    if (next is null) {
      return saved;
    }
    TaskRules.Validate(next);
    tasks.Add(next);
    createdId = next.Id;
    return saved with { NextOccurrenceId = next.Id };
  }

  /// <summary>
  /// Keeps a recurring task connected to the same projects as its completed occurrence.
  /// </summary>
  private static List<RenovationRecord> LinkNextOccurrence(
      IReadOnlyList<RenovationRecord> projects, Guid previousId, Guid nextId) {
    return projects.Select(project =>
        project.LinkedTaskIds?.Contains(previousId) == true &&
        !project.LinkedTaskIds.Contains(nextId)
            ? project with { LinkedTaskIds = [.. project.LinkedTaskIds, nextId] }
            : project).ToList();
  }

  /// <summary>
  /// Checks saved collection values instead of comparing their in-memory references.
  /// </summary>
  private static bool SameRenovation(RenovationRecord left, RenovationRecord right) {
    RenovationRecord leftScalars = left with { LinkedTaskIds = null, Checklist = null };
    RenovationRecord rightScalars = right with { LinkedTaskIds = null, Checklist = null };
    return leftScalars == rightScalars &&
        (left.LinkedTaskIds ?? []).SequenceEqual(right.LinkedTaskIds ?? []) &&
        (left.Checklist ?? []).SequenceEqual(right.Checklist ?? []);
  }

  /// <summary>
  /// Validates and snapshots project task links and checklist items before saving.
  /// </summary>
  private static RenovationRecord CopyRenovationAttachments(RenovationRecord project,
      IReadOnlyList<TaskRecord> tasks, RenovationRecord? original) {
    List<Guid> links = project.LinkedTaskIds?.ToList() ?? [];
    List<RenovationChecklistItem> checklist = project.Checklist?.ToList() ?? [];
    if (tasks.Any(task => task is null) || links.Any(id => id == Guid.Empty) ||
        links.Distinct().Count() != links.Count) {
      throw new ArgumentException("The project contains invalid or duplicate linked tasks.");
    }
    foreach (Guid id in links) {
      List<TaskRecord> matching = tasks.Where(task => task.Id == id).ToList();
      if (matching.Count != 1 ||
          (matching[0].IsArchived && original?.LinkedTaskIds?.Contains(id) != true)) {
        throw new InvalidOperationException(
            "A linked task is missing, archived, or changed. Reload the project and try again.");
      }
    }
    if (checklist.Any(item => item is null || item.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.Title)) ||
        checklist.Select(item => item.Id).Distinct().Count() != checklist.Count) {
      throw new ArgumentException("The checklist contains invalid or duplicate entries.");
    }
    return project with { LinkedTaskIds = links, Checklist = checklist };
  }

  /// <summary>Rejects malformed new collection fields before a project reaches checklist UI.</summary>
  private static bool HasValidStoredAttachments(RenovationRecord project) {
    IReadOnlyList<Guid> links = project.LinkedTaskIds ?? [];
    IReadOnlyList<RenovationChecklistItem> checklist = project.Checklist ?? [];
    return links.All(id => id != Guid.Empty) && links.Distinct().Count() == links.Count &&
        checklist.All(item => item is not null && item.Id != Guid.Empty &&
            !string.IsNullOrWhiteSpace(item.Title)) &&
        checklist.Select(item => item.Id).Distinct().Count() == checklist.Count;
  }

  /// <summary>Stops writes before the persisted account revision can overflow.</summary>
  private static void EnsureRevisionCanAdvance(AccountRecord account) {
    if (account.Revision == int.MaxValue) {
      throw new InvalidDataException("The account revision cannot be increased.");
    }
  }

  /// <summary>
  /// Writes an entire account to a new file before atomically replacing the original.
  /// </summary>
  private static void WriteAccountAtomically(string path, AccountRecord account) {
    string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try {
      using (FileStream stream = new(
          tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
        JsonSerializer.Serialize(stream, account, JsonOptions);
        stream.Flush(true);
      }
      File.Move(tempPath, path, overwrite: true);
    } finally {
      File.Delete(tempPath);
    }
  }

  /// <summary>Publishes a complete new account atomically without replacing an existing file.</summary>
  public void CreateAccount(Account account) {
    ArgumentNullException.ThrowIfNull(account);
    AccountRecord record = account.Snapshot();
    Directory.CreateDirectory(directoryPath);
    string path = GetAccountPath(record.UserName);
    AccountRecord savedRecord = record with { Revision = 1 };

    // BEFORE:
    // using FileStream stream = new(
    //     path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    // AccountRecord savedRecord = record with { Revision = 1 };
    // JsonSerializer.Serialize(stream, savedRecord, JsonOptions);
    // stream.Flush(true);
    // WHY: A failed/interrupted write left a partial final .json file that blocked future loads.
    // AFTER: Flush a uniquely named temporary file first, then publish without overwrite.
    // The move is the duplicate-name guard even if two registrations race after preflight.
    string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try {
      using (FileStream stream = new(
          tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
        JsonSerializer.Serialize(stream, savedRecord, JsonOptions);
        stream.Flush(true);
      }
      try {
        File.Move(tempPath, path, overwrite: false);
      } catch (IOException ex) when (File.Exists(path)) {
        // Preserve the existing file, including damaged data awaiting recovery.
        throw new AccountAlreadyExistsException(ex);
      }
    } finally {
      // Cleanup must not hide the original save/duplicate error. A leftover .tmp file is
      // ignored by account enumeration and can never masquerade as a finished registration.
      try {
        File.Delete(tempPath);
      } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        System.Diagnostics.Debug.WriteLine(
            $"Account temporary-file cleanup failed: {ex.GetType().Name}");
      }
    }
  }
    // Reads one account record from its JSON file.
    private static AccountRecord ReadAccount(string path)
    {
        try
        {   // Open the file for reading.
            using FileStream stream = File.OpenRead(path);
            // Deserialize the JSON into an AccountRecord.
            // This is so we can validate the data before creating an Account object.
            AccountRecord? record = JsonSerializer.Deserialize<AccountRecord>(stream);
            // Validate the record to ensure it has all required fields and correct schema/revision.
            if (record is null ||
                record.Schema != 3 ||
                record.Revision < 1 ||
                string.IsNullOrWhiteSpace(record.UserName) ||
                string.IsNullOrWhiteSpace(record.FirstName) ||
                string.IsNullOrWhiteSpace(record.LastName) ||
                !PasswordSecurity.IsValid(record.Password) ||
                record.Tasks is null ||
                record.Renovations is null ||
                // BEFORE: record.Renovations.Any(project => project is null)) {
                // WHY: Malformed new checklist/link fields could reach UI predicates and crash.
                // AFTER (the earlier attachment change): Validate introduced collection fields;
                // optional legacy null collections stay valid. The audit fix now also validates
                // scalar fields and task records in ValidateStoredRecords below.
                record.Renovations.Any(project => project is null ||
                    !HasValidStoredAttachments(project))) {
                // The record is invalid or missing required fields.
                throw new InvalidDataException(
                    "An account file contains invalid data.");
            }
            // BEFORE: return record; followed only envelope and attachment validation.
            // WHY: Null/duplicate tasks and invalid task/project scalars reached filters,
            // notifications, and editors even though those callers require usable records.
            // AFTER: Validate every record without rewriting damaged data. Missing optional
            // legacy metadata and unchanged historical dates remain valid.
            ValidateStoredRecords(record);
            // Return the valid record.
            return record;
        }
        catch (JsonException ex)
        {   // The JSON is malformed or cannot be deserialized.
            throw new InvalidDataException(
                "An account file contains invalid JSON.", ex);
        }
    }

  /// <summary>Validates stored records while retaining optional legacy and historical values.</summary>
  private static void ValidateStoredRecords(AccountRecord account) {
    HashSet<Guid> taskIds = new();
    foreach (TaskRecord task in account.Tasks) {
      try {
        TaskRules.Validate(task);
      } catch (ArgumentException ex) {
        throw new InvalidDataException("An account file contains an invalid task.", ex);
      }
      if (!taskIds.Add(task.Id)) {
        throw new InvalidDataException("The account contains duplicate task IDs.");
      }
    }

    HashSet<Guid> projectIds = new();
    foreach (RenovationRecord project in account.Renovations) {
      if (project.Id == Guid.Empty || !projectIds.Add(project.Id) ||
          string.IsNullOrWhiteSpace(project.Name) || project.Description is null ||
          !Enum.IsDefined(project.Status) || project.EstimatedCost < 0 || project.ActualCost < 0 ||
          (project.TargetCompletionDate.HasValue &&
              project.TargetCompletionDate.Value.Date < project.StartDate.Date)) {
        throw new InvalidDataException("An account file contains an invalid renovation.");
      }
    }
  }
}

/// <summary>Distinguishes a reserved username from other registration storage failures.</summary>
internal sealed class AccountAlreadyExistsException : IOException {
  /// <summary>Retains the failed publication as the underlying diagnostic.</summary>
  public AccountAlreadyExistsException(IOException innerException)
      : base("An account with that username already exists.", innerException) { }
}
