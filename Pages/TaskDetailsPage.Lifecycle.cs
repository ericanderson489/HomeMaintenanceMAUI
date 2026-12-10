using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI;

public partial class TaskDetailsPage {
  /// <summary>Protects the task snapshot while a lifecycle action is pending.</summary>
  private bool _isChangingLifecycle;

  /// <summary>Notifies linked renovation views after any successful task mutation.</summary>
  internal event Action? TasksChanged;

  /// <summary>Notifies the originating table to remove a permanently deleted row.</summary>
  internal event Action<Guid>? TaskDeleted;

  /// <summary>Keeps archives read-only and guards overlapping actions.</summary>
  private void UpdateTaskActionButtons() {
    bool idle = !_isChangingLifecycle && !_isSavingStatus && !_isOpeningEditor && !_isClosing;
    StatusPicker.IsEnabled = idle && !_task.IsArchived;
    EditTaskButton.IsEnabled = idle && !_task.IsArchived;
    ArchiveTaskButton.IsEnabled = idle;
    DeleteTaskButton.IsEnabled = idle;
    CloseButton.IsEnabled = idle;
    ArchiveTaskButton.Text = _task.IsArchived ? "Restore task" : "Archive task";
    ArchivedHintLabel.IsVisible = _task.IsArchived;
  }

  /// <summary>Archives or restores the task without changing its completion status.</summary>
  private async void OnArchiveTaskClicked(object? sender, EventArgs e) {
    await ChangeTaskLifecycleAsync(delete: false);
  }

  /// <summary>Confirms deletion and returns to the originating list after success.</summary>
  private async void OnDeleteTaskClicked(object? sender, EventArgs e) {
    await ChangeTaskLifecycleAsync(delete: true);
  }

  /// <summary>Persists the requested disposition before changing the displayed record.</summary>
  private async Task ChangeTaskLifecycleAsync(bool delete) {
    if (_isChangingLifecycle || _isSavingStatus || _isOpeningEditor || _isClosing) {
      return;
    }
    _isChangingLifecycle = true;
    UpdateTaskActionButtons();
    try {
      TaskLifecycleAction action = delete ? TaskLifecycleAction.Delete :
          _task.IsArchived ? TaskLifecycleAction.Restore : TaskLifecycleAction.Archive;
      TaskLifecycleResult? result = await TaskLifecycleActions.TryExecuteAsync(
          this, _taskOwnerUsername, _task, action);
      if (result?.SavedTask is TaskRecord saved) {
        ShowTask(saved);
        TaskStatusSaved?.Invoke(saved);
        TasksChanged?.Invoke();
      } else if (result is not null) {
        TaskDeleted?.Invoke(_task.Id);
        TasksChanged?.Invoke();
        await Navigation.PopAsync();
      }
    } finally {
      _isChangingLifecycle = false;
      UpdateTaskActionButtons();
    }
  }

  /// <summary>Forwards editor saves to refresh recurrence and linked project views.</summary>
  private void OnTaskEdited(TaskRecord saved) {
    ShowTask(saved);
    TaskStatusSaved?.Invoke(saved);
    TasksChanged?.Invoke();
  }
}
