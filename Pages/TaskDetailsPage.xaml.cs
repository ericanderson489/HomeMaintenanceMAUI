using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI {
  // NEW FILE: No TaskDetailsPage class existed on the branch before these local GUI changes.
  // The page now displays a clicked task, opens its editor, and refreshes after a saved edit.
  /// <summary>
  /// Displays a selected task and opens its editor without accessing task storage directly.
  /// </summary>
  public partial class TaskDetailsPage : ContentPage {
    /// <summary>Prevents repeated Close clicks from navigating back more than once.</summary>
    private bool _isClosing;

    /// <summary>The latest saved snapshot, reused when opening the editor again.</summary>
    private TaskRecord _task;

    /// <summary>Prevents repeated Edit clicks from opening more than one editor.</summary>
    private bool _isOpeningEditor;
    // Identifies the account that originally opened this task.
    private readonly string? _taskOwnerUsername;

    // Prevents overlapping saves and navigation during saving.
    private bool _isSavingStatus;

    // Notifies the originating task list after a successful save.
    internal event Action<TaskRecord>? TaskStatusSaved;

    /// <summary>Copies the selected task's display values into the read-only job sheet.</summary>
    /// <param name="task">The existing record supplied by the task list.</param>
    internal TaskDetailsPage(TaskRecord task) {
      InitializeComponent();

      _task = task;

      _taskOwnerUsername =
          UserSession.CurrentAccount?.GetAccountUserName();

      ShowTask(task);

      // Subscribe after displaying the initial saved status.
      StatusPicker.StatusChangeRequested += OnTaskStatusChanged;
    }

    /// <summary>Refreshes the read-only fields and retains the snapshot for the next edit.</summary>
    /// <param name="task">The selected record or its successfully saved replacement.</param>
    private void ShowTask(TaskRecord task) {
      _task = task;
      TaskNameLabel.Text = task.Name;
      DescriptionLabel.Text = string.IsNullOrWhiteSpace(task.Description)
          ? "No notes added."
          : task.Description;
      DueDateLabel.Text = task.DueDate.ToString("MMM d, yyyy");
      StatusPicker.ShowStatus(task.Status);
      TaskTypeLabel.Text = task.Type;
      RepeatLabel.Text = task.Repeat.ToString();
      UpdateTaskActionButtons();
    }
    /// <summary>
    /// Saves a status change requested from the task details page.
    /// </summary>
    private async void OnTaskStatusChanged(object? sender, EventArgs e) {
      if (StatusPicker.SelectedItem is not Models.Status newStatus) {
        return;
      }

      // Prevent saves during navigation or another save.
      // BEFORE: if (_isSavingStatus || _isOpeningEditor ||
      //     _isClosing || newStatus == _task.Status) {
      // AFTER: Also guard lifecycle saves and prevent edits to archived records.
      if (_isSavingStatus || _isOpeningEditor || _isChangingLifecycle ||
          _isClosing || _task.IsArchived || newStatus == _task.Status) {
        StatusPicker.ShowStatus(_task.Status);
        return;
      }

      _isSavingStatus = true;

      // BEFORE:
      // StatusPicker.IsEnabled = false;
      // EditTaskButton.IsEnabled = false;
      // CloseButton.IsEnabled = false;
      // AFTER: Include Archive/Restore and Delete in the same save-state guard.
      UpdateTaskActionButtons();

      TaskRecord saved;

      try {
        string? username =
            UserSession.CurrentAccount?.GetAccountUserName();

        // Verify that the current account owns the task.
        if (username is null ||
            !string.Equals(username, _taskOwnerUsername,
                StringComparison.Ordinal)) {
          throw new InvalidOperationException(
              "Sign in again and reopen the task.");
        }

        // Save using our existing persistence method.
        saved = new AccountStore().UpdateTaskStatus(
            username, _task, newStatus);
      } catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or
            InvalidDataException or InvalidOperationException or
            ArgumentException) {
        // Restore the previous status if saving fails.
        StatusPicker.ShowStatus(_task.Status);

        System.Diagnostics.Debug.WriteLine(
            $"Unable to save task status: {ex}");

        await DisplayAlert(
            "Status not saved",
            "The status could not be saved. " +
            "The previous selection was restored.",
            "OK");

        return;
      } finally {
        // BEFORE: StatusPicker.IsEnabled = true; EditTaskButton.IsEnabled = true;
        // CloseButton.IsEnabled = true;
        // AFTER: Respect archived state and enable the new lifecycle buttons only when idle.
        _isSavingStatus = false;
        UpdateTaskActionButtons();
      }

      // Display and retain the successfully saved record.
      ShowTask(saved);

      // Notify the originating task list.
      TaskStatusSaved?.Invoke(saved);
      TasksChanged?.Invoke();
    }
    /// <summary>Opens the existing task in the editor and refreshes details after it saves.</summary>
    private async void OnEditTaskClicked(object sender, EventArgs e) {
      // BEFORE: if (_isOpeningEditor || _isClosing || _isSavingStatus) {
      // AFTER: Restore archived tasks first, and wait for lifecycle writes before editing.
      if (_isOpeningEditor || _isClosing || _isSavingStatus ||
          _isChangingLifecycle || _task.IsArchived) {
        return;
      }

      _isOpeningEditor = true;

      // BEFORE: EditTaskButton.IsEnabled = false; CloseButton.IsEnabled = false;
      // StatusPicker.IsEnabled = false;
      // AFTER: Guard all actions while the editor is opening.
      UpdateTaskActionButtons();

      try {
        var editor = new TaskEditorPage(_task);

        // BEFORE: editor.TaskSaved += ShowTask;
        // WHY: Only the detail labels refreshed; recurrence or linked-project lists stayed stale.
        // AFTER: Forward the save to list and linked renovation listeners as well.
        editor.TaskSaved += OnTaskEdited;

        await Navigation.PushAsync(editor);
      } finally {
        _isOpeningEditor = false;

        // BEFORE: EditTaskButton.IsEnabled = true; CloseButton.IsEnabled = true;
        // StatusPicker.IsEnabled = true;
        // AFTER: Restore only actions allowed by the task's current archive state.
        UpdateTaskActionButtons();
      }
    }

    /// <summary>Returns to the task list without saving or modifying the selected record.</summary>
    private async void OnCloseClicked(object sender, EventArgs e) {
      // BEFORE: if (_isClosing) {
      // AFTER: if (_isClosing || _isOpeningEditor) { avoids closing during an Edit transition.
      // BEFORE: if (_isClosing || _isOpeningEditor || _isSavingStatus) {
      // AFTER: Await lifecycle confirmation/save before closing the task being changed.
      if (_isClosing || _isOpeningEditor || _isSavingStatus || _isChangingLifecycle) {
        return;
      }

      _isClosing = true;
      UpdateTaskActionButtons();
      try {
        await Navigation.PopAsync();
      } finally {
        _isClosing = false;
        UpdateTaskActionButtons();
      }
    }
  }
}
