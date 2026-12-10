using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI {
  /// <summary>
  /// Displays tasks and handles requested status changes.
  /// </summary>
  public partial class TaskListView : ContentView {
    /// <summary>Holds the selected display record for the footer's details action.</summary>
    private TaskRecord? _selectedTask;
    /// <summary>Prevents multiple pages from opening for rapid repeated row clicks.</summary>
    private bool _isOpeningDetails;
    // Prevents overlapping status save requests.
    private bool _isSavingStatus;

    // Identifies the account that owns the displayed tasks.
    private string? _taskOwnerUsername;

    // Notifies the parent view when a task status is saved.
    internal event Action<TaskRecord>? TaskStatusSaved;
    // BEFORE: The table had no retained source list or selected ordering field.
    // AFTER: Keep a GUI-only snapshot and selected sort; account storage remains untouched.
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
    /// <summary>
    /// Loads the tasks and records which account owns them.
    /// </summary>
    internal void SetTasks(IReadOnlyList<TaskRecord> tasks) {
      _sourceTasks = tasks.ToArray();

      _taskOwnerUsername =
          UserSession.CurrentAccount?.GetAccountUserName();

      ShowTaskRows();
    }

    /// <summary>
    /// Displays the cached tasks using the current sort order.
    /// </summary>
    private void ShowTaskRows() {
      IReadOnlyList<TaskRecord> tasks =
          WorkshopTaskOrdering.Order(_sourceTasks, _sortOrder);

      TaskRows.ItemsSource = tasks;
      EmptyMessageLabel.IsVisible = tasks.Count == 0;

      // Clear the previous row selection.
      TaskRows.SelectedItem = null;
      _selectedTask = null;

      // BEFORE: ViewDetailsButton.IsEnabled = false;
      // AFTER: All three footer actions follow the cleared selection and current save state.
      UpdateTaskActionButtons();
      SelectionHintLabel.IsVisible = tasks.Count > 0;
    }

    /// <summary>Changes this table's order without reloading or writing task storage.</summary>
    /// <param name="order">The ordering requested by this table's header control.</param>
    internal void SetSortOrder(WorkshopTaskSort order) {
      if (_sortOrder == order) {
        return;
      }

      _sortOrder = order;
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
      // BEFORE: ViewDetailsButton.IsEnabled = _selectedTask is not null && !_isOpeningDetails;
      // AFTER: Selection enables View details, Archive/Restore, and Delete consistently.
      UpdateTaskActionButtons();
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

    /// <summary>Shows a read-only page and guards against duplicate navigation from rapid clicks.</summary>
    private async Task OpenTaskDetailsAsync(TaskRecord task) {
      // NEW: No details navigation existed. Push the new page with the selected record.
      // BEFORE: if (_isOpeningDetails) {
      // AFTER: Prevent navigation while another action still owns this task snapshot.
      if (_isOpeningDetails || _isSavingStatus || _isChangingLifecycle) {
        return;
      }

      _isOpeningDetails = true;
      UpdateTaskActionButtons();
      try {
        // Pass the existing immutable record directly; no account or task data is written.
        var details = new TaskDetailsPage(task);

        // Receive the updated record when its status changes.
        details.TaskStatusSaved += AcceptSavedTask;
        // Deletion removes the row; it never passes an archived replacement to the table.
        details.TaskDeleted += AcceptDeletedTask;

        await Navigation.PushAsync(details);
      } finally {
        _isOpeningDetails = false;
        UpdateTaskActionButtons();
      }
    }
    /// <summary>
    /// Saves a status change for the task associated with
    /// the dropdown that raised the event.
    /// </summary>
    private async void OnTaskStatusChanged(object? sender, EventArgs e) {
      // Identify the picker, its associated task, and the new status.
      if (sender is not WorkshopStatusPicker picker ||
          picker.BindingContext is not TaskRecord currentTask ||
          picker.SelectedItem is not Models.Status newStatus) {
        return;
      }

      // Prevent overlapping saves and unnecessary status changes.
      // BEFORE: if (_isSavingStatus || currentTask.Status == newStatus) {
      // AFTER: An archived record must be restored before status edits; serialize all actions.
      if (_isSavingStatus || _isChangingLifecycle || _isOpeningDetails ||
          currentTask.IsArchived || currentTask.Status == newStatus) {
        picker.ShowStatus(currentTask.Status);
        return;
      }

      _isSavingStatus = true;
      picker.IsEnabled = false;
      UpdateTaskActionButtons();

      TaskRecord saved;

      try {
        string? username =
            UserSession.CurrentAccount?.GetAccountUserName();

        // Verify that the displayed task belongs to the current account.
        if (username is null ||
            !string.Equals(username, _taskOwnerUsername,
                StringComparison.Ordinal)) {
          throw new InvalidOperationException(
              "Sign in again and reopen the task.");
        }

        // Persist the new status using AccountStore.
        saved = new AccountStore().UpdateTaskStatus(
            username, currentTask, newStatus);
      } catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or
            InvalidDataException or InvalidOperationException or
            ArgumentException) {
        // Restore the previous status if saving failed.
        picker.ShowStatus(currentTask.Status);

        System.Diagnostics.Debug.WriteLine(
            $"Unable to save task status: {ex}");

        await Shell.Current.DisplayAlert(
            "Status not saved",
            "The status could not be saved. " +
            "The previous selection was restored.",
            "OK");

        return;
      } finally {
        picker.IsEnabled = !currentTask.IsArchived;
        _isSavingStatus = false;
        UpdateTaskActionButtons();
      }

      // Accept the persisted status and refresh the displayed record.
      picker.ShowStatus(saved.Status);
      AcceptSavedTask(saved);
    }
    /// <summary>
    /// Replaces the displayed task with the persisted record
    /// and notifies the parent view of the change.
    /// </summary>
    private void AcceptSavedTask(TaskRecord saved) {
      _sourceTasks = _sourceTasks
          .Select(task => task.Id == saved.Id ? saved : task)
          .ToArray();

      ShowTaskRows();

      TaskStatusSaved?.Invoke(saved);
    }
  }
}
