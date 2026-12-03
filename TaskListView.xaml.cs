using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI {
  /// <summary>Displays tasks and saves explicitly requested status changes.</summary>
  public partial class TaskListView : ContentView {
    /// <summary>Holds the selected display record for the footer's details action.</summary>
    private TaskRecord? _selectedTask;
    /// <summary>Prevents multiple pages from opening for rapid repeated row clicks.</summary>
    private bool _isOpeningDetails;

    /// <summary>Prevents another status request while a save or its error alert is pending.</summary>
    private bool _isSavingStatus;

    /// <summary>Identifies the account whose records were last supplied to this table.</summary>
    private string? _taskOwnerUsername;

    /// <summary>Notifies the dashboard after a row or its details page saves a status.</summary>
    internal event Action<TaskRecord>? TaskStatusSaved;

    // BEFORE: The table had no retained source list or selected ordering field.
    // AFTER: Keep a display snapshot and selected sort; sorting never writes account storage.
    /// <summary>Retains the records last supplied by the existing list-loading code.</summary>
    private IReadOnlyList<TaskRecord> _sourceTasks = Array.Empty<TaskRecord>();

    /// <summary>Remembers this table's display order when its records are refreshed.</summary>
    private WorkshopTaskSort _sortOrder = WorkshopTaskSort.DueDate;

    /// <summary>Loads the task rows, selection hint, and initially inactive details action.</summary>
    public TaskListView() {
      InitializeComponent();
    }

    /// <summary>Gets or sets the empty-state caption without consulting a task source.</summary>
    public string EmptyMessage {
      get { return EmptyMessageLabel.Text; }
      set { EmptyMessageLabel.Text = value; }
    }
    /// <summary>Displays the supplied records and clears selection when the list is refreshed.</summary>
    internal void SetTasks(IReadOnlyList<TaskRecord> tasks) {
      // BEFORE: The first executable line was TaskRows.ItemsSource = tasks;
      // The earlier sorting change prepended the two lines below and kept the original ItemsSource and
      // empty-message assignments unchanged. Sorting copies references, not task values:
      // _sourceTasks = tasks.ToArray();
      // tasks = WorkshopTaskOrdering.Order(_sourceTasks, _sortOrder);
      _sourceTasks = tasks.ToArray();
      // BEFORE: tasks = WorkshopTaskOrdering.Order(_sourceTasks, _sortOrder);
      // followed by the display assignments now in ShowTaskRows below.
      // AFTER: Remember ownership when loading records, then reuse the same display code.
      // Sorting or accepting a save must not reassociate cached records with another login.
      _taskOwnerUsername = UserSession.CurrentAccount?.GetAccountUserName();
      ShowTaskRows();
    }

    /// <summary>Renders the cached records without changing their account or sort preference.</summary>
    private void ShowTaskRows() {
      IReadOnlyList<TaskRecord> tasks = WorkshopTaskOrdering.Order(_sourceTasks, _sortOrder);
      // BEFORE: SetTasks only assigned these two display values:
      // TaskRows.ItemsSource = tasks;
      // EmptyMessageLabel.IsVisible = tasks.Count == 0;
      // AFTER: Keep both assignments and clear the previous selection with:
      // TaskRows.SelectedItem = null;
      // _selectedTask = null;
      // ViewDetailsButton.IsEnabled = false;
      // SelectionHintLabel.IsVisible = tasks.Count > 0;
      TaskRows.ItemsSource = tasks;
      EmptyMessageLabel.IsVisible = tasks.Count == 0;
      TaskRows.SelectedItem = null;
      _selectedTask = null;
      ViewDetailsButton.IsEnabled = false;
      SelectionHintLabel.IsVisible = tasks.Count > 0;
    }

    /// <summary>Changes this table's order without reloading or writing task storage.</summary>
    /// <param name="order">The ordering requested by this table's header control.</param>
    internal void SetSortOrder(WorkshopTaskSort order) {
      // BEFORE: No SetSortOrder method existed.
      // AFTER: Reuse the GUI refresh with the cached records and the selected display order.
      if (_sortOrder == order) {
        return;
      }
      _sortOrder = order;
      // BEFORE: SetTasks(_sourceTasks);
      // AFTER: Render the snapshot without changing the account captured when it loaded.
      ShowTaskRows();
    }

    /// <summary>Keeps headings and rows aligned at a readable width when the viewport resizes.</summary>
    private void OnTaskViewportSizeChanged(object? sender, EventArgs e) {
      // BEFORE: No viewport-size handler existed. The XAML table used:
      // MinimumWidthRequest="640"
      // WidthRequest="{Binding Width, Source={x:Reference TaskTableViewport}}"
      // This let children measure at the narrow viewport width before arranging wider.
      // AFTER: Set the final width before child measurement and let the horizontal
      // viewport expose wider columns. This changes layout only, never task records.
      if (sender is not ScrollView viewport || TaskTable is null ||
          !double.IsFinite(viewport.Width)) {
        return;
      }

      TaskTable.WidthRequest = Math.Max(640, viewport.Width);
    }

    /// <summary>Tracks the selected row for the footer action without modifying its record.</summary>
    private void OnTaskSelectionChanged(object? sender, SelectionChangedEventArgs e) {
      // NEW: No selection handler existed. The selected row now enables View details.
      _selectedTask = e.CurrentSelection.FirstOrDefault() as TaskRecord;
      ViewDetailsButton.IsEnabled = _selectedTask is not null && !_isOpeningDetails;
    }

    /// <summary>Opens a double-clicked row; a single click only selects it.</summary>
    private async void OnTaskTapped(object? sender, TappedEventArgs e) {
      // BEFORE: <TapGestureRecognizer Tapped="OnTaskTapped" CommandParameter="{Binding .}" />
      // AFTER: The recognizer also sets NumberOfTapsRequired="2". This existing handler's
      // executable body is unchanged; a single click never calls it, but selection remains.
      if (e.Parameter is TaskRecord task) {
        TaskRows.SelectedItem = task;
        await OpenTaskDetailsAsync(task);
      }
    }

    /// <summary>Opens the selected record when the footer button is activated.</summary>
    private async void OnViewDetailsClicked(object? sender, EventArgs e) {
      // NEW: View details previously had no Clicked handler and stayed disabled.
      if (_selectedTask is not null) {
        await OpenTaskDetailsAsync(_selectedTask);
      }
    }

    /// <summary>Shows task details and guards against duplicate navigation from rapid clicks.</summary>
    private async Task OpenTaskDetailsAsync(TaskRecord task) {
      // NEW: No details navigation existed. Push the new page with the selected record.
      if (_isOpeningDetails) {
        return;
      }

      _isOpeningDetails = true;
      ViewDetailsButton.IsEnabled = false;
      try {
        // Pass the existing immutable record directly; no account or task data is written.
        // BEFORE: await Navigation.PushAsync(new TaskDetailsPage(task));
        // AFTER: Relay successful details status saves so both dashboard tables refresh.
        var details = new TaskDetailsPage(task);
        details.TaskStatusSaved += AcceptSavedTask;
        await Navigation.PushAsync(details);
      } finally {
        _isOpeningDetails = false;
        ViewDetailsButton.IsEnabled = _selectedTask is not null;
      }
    }
    /// <summary>Saves the task belonging to the changed dropdown, independently of row selection.</summary>
    private async void OnTaskStatusChanged(object? sender, EventArgs e) {
      // BEFORE (the complete executable body of OnTaskTypeChanged):
      // if (sender is not WorkshopStatusPicker picker || picker.SelectedIndex == -1)
      //   return;
      // if (picker.BindingContext is not TaskRecord currentTask)
      //   return;
      // if (_selectedTask is null || UserSession.CurrentAccount is null)
      //   return;
      // Models.Status newStatus = (Models.Status)picker.SelectedIndex;
      // if (currentTask.Status == newStatus)
      //   return;
      // TaskRecord updatedTask = currentTask with { Status = newStatus };
      // updatedTask = new AccountStore().UpdateTask(UserSession.CurrentAccount.GetAccountUserName(), _selectedTask, updatedTask);
      // WHY: A dropdown click need not select a row. The old guard skipped such saves;
      // a different selected row supplied the wrong ID. UpdateTask also intentionally
      // excludes Status, and its returned snapshot was never displayed.
      // AFTER: Save the dropdown's own snapshot through the status-only operation,
      // then publish the saved record. Restore the visible value if persistence fails.
      if (sender is not WorkshopStatusPicker picker ||
          picker.BindingContext is not TaskRecord currentTask ||
          picker.SelectedItem is not Models.Status newStatus) {
        return;
      }
      if (_isSavingStatus || currentTask.Status == newStatus) {
        picker.ShowStatus(currentTask.Status);
        return;
      }

      _isSavingStatus = true;
      picker.IsEnabled = false;
      try {
        string? username = UserSession.CurrentAccount?.GetAccountUserName();
        if (username is null || !string.Equals(username, _taskOwnerUsername,
            StringComparison.Ordinal)) {
          throw new InvalidOperationException(
              "Sign in again and reopen the task before changing its status.");
        }
        TaskRecord saved = new AccountStore().UpdateTaskStatus(username, currentTask, newStatus);
        picker.ShowStatus(saved.Status);
        AcceptSavedTask(saved);
      } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
          InvalidDataException or InvalidOperationException or ArgumentException) {
        picker.ShowStatus(currentTask.Status);
        System.Diagnostics.Debug.WriteLine($"Unable to save task status: {ex}");
        await Shell.Current.DisplayAlert("Status not saved",
            "The status could not be saved. The previous selection was restored. " +
            "Reopen the task to load its latest saved value, then try again.", "OK");
      } finally {
        picker.IsEnabled = true;
        _isSavingStatus = false;
      }
    }

    /// <summary>Accepts a successful row/details save and asks the dashboard to reload its totals.</summary>
    /// <param name="saved">The record actually written by the status-saving operation.</param>
    private void AcceptSavedTask(TaskRecord saved) {
      // BEFORE: The old handler discarded updatedTask after UpdateTask returned.
      // AFTER: Replace only the matching display snapshot and notify the parent after saving.
      _sourceTasks = _sourceTasks.Select(task => task.Id == saved.Id ? saved : task).ToArray();
      ShowTaskRows();
      TaskStatusSaved?.Invoke(saved);
    }
  }
}
