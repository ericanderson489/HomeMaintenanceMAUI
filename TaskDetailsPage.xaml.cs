using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI {
  // NEW FILE: No TaskDetailsPage class existed on the branch before these local GUI changes.
  // The page now displays a clicked task, opens its editor, and refreshes after a saved edit.
  /// <summary>
  /// Displays a selected task, saves status choices, and opens its existing editor.
  /// </summary>
  public partial class TaskDetailsPage : ContentPage {
    /// <summary>Prevents repeated Close clicks from navigating back more than once.</summary>
    private bool _isClosing;

    /// <summary>The latest saved snapshot, reused when opening the editor again.</summary>
    private TaskRecord _task;

    /// <summary>Prevents repeated Edit clicks from opening more than one editor.</summary>
    private bool _isOpeningEditor;

    /// <summary>Identifies the account that opened this task, even if the session changes.</summary>
    private readonly string? _taskOwnerUsername;

    /// <summary>Prevents repeated saves/navigation while a status request or alert is pending.</summary>
    private bool _isSavingStatus;

    /// <summary>Notifies the originating table after a status was successfully persisted.</summary>
    internal event Action<TaskRecord>? TaskStatusSaved;

    /// <summary>Copies the selected task's display values into the read-only job sheet.</summary>
    /// <param name="task">The existing record supplied by the task list.</param>
    internal TaskDetailsPage(TaskRecord task) {
      InitializeComponent();
      _task = task;
      _taskOwnerUsername = UserSession.CurrentAccount?.GetAccountUserName();
      // BEFORE: The six display assignments now in ShowTask were directly in this constructor.
      // AFTER: ShowTask(task); also runs after a successful edit, refreshing the same labels.
      ShowTask(task);
      // BEFORE: ShowTask(task); was the constructor's last statement; no status save
      // handler existed. WHY: Changing the details picker updated only its own value.
      // AFTER: Subscribe after the initial display, so later user choices save immediately.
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
      // BEFORE: StatusPicker.DisplayStatus = task.Status;
      // AFTER: Synchronize selection even when Pending equals the property's default.
      // ShowStatus suppresses save requests when loading, after saving, or on rollback.
      StatusPicker.ShowStatus(task.Status);
      TaskTypeLabel.Text = task.Type;
      RepeatLabel.Text = task.Repeat.ToString();
    }

    /// <summary>Saves a requested disposition and retains the returned snapshot for editing.</summary>
    private async void OnTaskStatusChanged(object? sender, EventArgs e) {
      // BEFORE: No details selection/save handler existed. The picker only assigned:
      // DisplayStatus = selectedStatus;
      // WHY: Neither that control value nor _task was written to the account file.
      // AFTER: Save through UpdateTaskStatus, update _task, and notify the dashboard;
      // failed writes restore the last saved selection instead of appearing successful.
      if (StatusPicker.SelectedItem is not Models.Status newStatus) {
        return;
      }
      if (_isSavingStatus || _isOpeningEditor || _isClosing || newStatus == _task.Status) {
        StatusPicker.ShowStatus(_task.Status);
        return;
      }

      _isSavingStatus = true;
      StatusPicker.IsEnabled = false;
      EditTaskButton.IsEnabled = false;
      CloseButton.IsEnabled = false;
      try {
        string? username = UserSession.CurrentAccount?.GetAccountUserName();
        if (username is null || !string.Equals(username, _taskOwnerUsername,
            StringComparison.Ordinal)) {
          throw new InvalidOperationException(
              "Sign in again and reopen the task before changing its status.");
        }
        TaskRecord saved = new AccountStore().UpdateTaskStatus(username, _task, newStatus);
        ShowTask(saved);
        TaskStatusSaved?.Invoke(saved);
      } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
          InvalidDataException or InvalidOperationException or ArgumentException) {
        StatusPicker.ShowStatus(_task.Status);
        System.Diagnostics.Debug.WriteLine($"Unable to save task status: {ex}");
        await DisplayAlert("Status not saved",
            "The status could not be saved. The previous selection was restored. " +
            "Reopen the task to load its latest saved value, then try again.", "OK");
      } finally {
        StatusPicker.IsEnabled = true;
        EditTaskButton.IsEnabled = true;
        CloseButton.IsEnabled = true;
        _isSavingStatus = false;
      }
    }

    /// <summary>Opens the existing task in the editor and refreshes details after it saves.</summary>
    private async void OnEditTaskClicked(object sender, EventArgs e) {
      // BEFORE: EditTaskButton had IsEnabled="False" and no Clicked handler.
      // AFTER: Clicked="OnEditTaskClicked" opens new TaskEditorPage(_task), so Save has the
      // existing record's ID. This new handler does not create or write any task itself.
      // BEFORE: if (_isOpeningEditor || _isClosing)
      // AFTER: Also wait for status saving so the editor receives the saved snapshot.
      if (_isOpeningEditor || _isClosing || _isSavingStatus) {
        return;
      }
      _isOpeningEditor = true;
      EditTaskButton.IsEnabled = false;
      CloseButton.IsEnabled = false;
      StatusPicker.IsEnabled = false;
      try {
        var editor = new TaskEditorPage(_task);
        editor.TaskSaved += ShowTask;
        await Navigation.PushAsync(editor);
      } finally {
        _isOpeningEditor = false;
        EditTaskButton.IsEnabled = true;
        CloseButton.IsEnabled = true;
        StatusPicker.IsEnabled = true;
      }
    }

    /// <summary>Returns to the task list without saving or modifying the selected record.</summary>
    private async void OnCloseClicked(object sender, EventArgs e) {
      // BEFORE: if (_isClosing) {
      // AFTER: if (_isClosing || _isOpeningEditor) { avoids closing during an Edit transition.
      // BEFORE: if (_isClosing || _isOpeningEditor)
      // AFTER: Do not close while a status-save error is awaiting acknowledgement.
      if (_isClosing || _isOpeningEditor || _isSavingStatus) {
        return;
      }

      _isClosing = true;
      CloseButton.IsEnabled = false;
      try {
        await Navigation.PopAsync();
      } finally {
        _isClosing = false;
        CloseButton.IsEnabled = true;
      }
    }
  }
}
