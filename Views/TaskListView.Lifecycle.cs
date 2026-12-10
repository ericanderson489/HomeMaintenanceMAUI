using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI;

public partial class TaskListView {
  /// <summary>Blocks competing navigation and task actions during a save.</summary>
  private bool _isChangingLifecycle;

  /// <summary>Requests a reload after a record is permanently removed.</summary>
  internal event Action? TasksChanged;

  /// <summary>Updates selection-dependent buttons without changing the selected task.</summary>
  private void UpdateTaskActionButtons() {
    bool canAct = _selectedTask is not null && !_isOpeningDetails &&
        !_isSavingStatus && !_isChangingLifecycle;
    ViewDetailsButton.IsEnabled = canAct;
    ArchiveTaskButton.IsEnabled = canAct;
    DeleteTaskButton.IsEnabled = canAct;
    ArchiveTaskButton.Text = _selectedTask?.IsArchived == true ? "Restore" : "Archive";
  }

  /// <summary>Archives the selected task, or restores it when viewing the archive.</summary>
  private async void OnArchiveTaskClicked(object? sender, EventArgs e) {
    await ChangeSelectedTaskAsync(delete: false);
  }

  /// <summary>Requests permanent removal of the selected record.</summary>
  private async void OnDeleteTaskClicked(object? sender, EventArgs e) {
    await ChangeSelectedTaskAsync(delete: true);
  }

  /// <summary>Captures the selection before confirmation and changes only that task.</summary>
  private async Task ChangeSelectedTaskAsync(bool delete) {
    if (_selectedTask is not TaskRecord task || _isChangingLifecycle ||
        _isSavingStatus || _isOpeningDetails) {
      return;
    }

    _isChangingLifecycle = true;
    UpdateTaskActionButtons();
    try {
      TaskLifecycleAction action = delete ? TaskLifecycleAction.Delete :
          task.IsArchived ? TaskLifecycleAction.Restore : TaskLifecycleAction.Archive;
      TaskLifecycleResult? result = await TaskLifecycleActions.TryExecuteAsync(
          Shell.Current.CurrentPage, _taskOwnerUsername, task, action);
      if (result?.SavedTask is TaskRecord saved) {
        AcceptSavedTask(saved);
      } else if (result is not null) {
        AcceptDeletedTask(task.Id);
      }
    } finally {
      _isChangingLifecycle = false;
      UpdateTaskActionButtons();
    }
  }

  /// <summary>Removes a deleted row immediately and refreshes dashboard totals.</summary>
  private void AcceptDeletedTask(Guid taskId) {
    _sourceTasks = _sourceTasks.Where(task => task.Id != taskId).ToArray();
    ShowTaskRows();
    TasksChanged?.Invoke();
  }
}
