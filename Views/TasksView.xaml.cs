using HomeMaintenanceMAUI.Models.Records; // Added 11/11/26
using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Services;
using Microsoft.Maui.Dispatching;

namespace HomeMaintenanceMAUI {
  /// <summary>
  /// Displays unarchived jobs by default and offers explicit status/archive filters.
  /// </summary>
  public partial class TasksView : ContentView {
    /// <summary>
    /// Retains the account's tasks so changing filters does not change saved records.
    /// </summary>
    private IReadOnlyList<TaskRecord> _sourceTasks = Array.Empty<TaskRecord>();

    /// <summary>Remembers the local date used to produce the current filtered rows.</summary>
    private DateTime _filterDate = DateTime.MinValue;

    /// <summary>Checks date boundaries only while this view is attached to a window.</summary>
    private IDispatcherTimer? _filterTimer;
    /// <summary>Loads the task table with All jobs selected, including completed work.</summary>
    public TasksView() {
      InitializeComponent();
      // Select after XAML populates Items; the initial filter includes pending and completed jobs.
      JobFilterPicker.SelectedIndex = 0;
      // BEFORE: The constructor ended after JobFilterPicker.SelectedIndex = 0;
      // WHY: An already-open Due soon or Overdue list never reclassified rows at midnight.
      // AFTER: Observe the view lifetime and refresh date-based membership after a date change.
      Loaded += OnFilterLoaded;
      Unloaded += OnFilterUnloaded;
    }
    /// <summary>
    /// Refreshes the current filter after creation, editing, or a lifecycle action.
    /// </summary>
    internal void SetTasks(IReadOnlyList<TaskRecord> tasks) {
      _sourceTasks = tasks;
      ApplyJobFilter();
    }

    /// <summary>Applies the user's chosen view without changing any task disposition.</summary>
    private void OnJobFilterChanged(object? sender, EventArgs e) {
      ApplyJobFilter();
    }

    /// <summary>
    /// Keeps completed jobs visible until archived and confines archives to their view.
    /// </summary>
    private void ApplyJobFilter() {
      if (JobList is null)
        return;

      // BEFORE: No date was retained when this list was materialized.
      // AFTER: Capture before filtering, so a midnight rollover during computation leaves
      // an older date that the next timer tick will refresh instead of marking stale rows fresh.
      _filterDate = DateTime.Today;

      // BEFORE:
      // IEnumerable<TaskRecord> filteredTasks = JobFilterPicker.SelectedItem as string switch {
      // WHY: The switch input was ambiguous, and All jobs also exposed archived records.
      // AFTER: Explicitly switch on the selected string; All jobs means all unarchived statuses.
      IEnumerable<TaskRecord> filteredTasks = (JobFilterPicker.SelectedItem as string) switch {
        "All active" => _sourceTasks.Where(task =>
            !task.IsArchived && task.Status == Status.Pending),
        "Overdue" => MaintenanceReminderService.OverdueTasks(_sourceTasks),
        "Due soon" => MaintenanceReminderService.DueWithinSevenDays(_sourceTasks),
        "Completed" => _sourceTasks.Where(task =>
            !task.IsArchived && task.Status == Status.Complete),
        "Archived" => _sourceTasks.Where(task => task.IsArchived),
        // BEFORE: _ => _sourceTasks
        // AFTER: Completed jobs remain here until archived. Delete removes the stored record.
        _ => _sourceTasks.Where(task => !task.IsArchived)
      };

      JobList.SetTasks(filteredTasks.ToList());
    }

    /// <summary>Refreshes an old date classification and starts the display-only timer.</summary>
    private void OnFilterLoaded(object? sender, EventArgs e) {
      // BEFORE: No Tasks-view date timer or Loaded handler existed.
      // AFTER: A single timer covers a view left open overnight, including resume from sleep.
      if (_filterTimer is null) {
        _filterTimer = Dispatcher.CreateTimer();
        _filterTimer.Interval = TimeSpan.FromSeconds(30);
        _filterTimer.Tick += OnFilterTimerTick;
      }
      OnFilterTimerTick(this, EventArgs.Empty);
      _filterTimer.Start();
    }

    /// <summary>Stops the timer and releases its callback when the view leaves the window.</summary>
    private void OnFilterUnloaded(object? sender, EventArgs e) {
      if (_filterTimer is null) {
        return;
      }
      _filterTimer.Stop();
      _filterTimer.Tick -= OnFilterTimerTick;
      _filterTimer = null;
    }

    /// <summary>Reapplies date-dependent filters without reading or changing account storage.</summary>
    private void OnFilterTimerTick(object? sender, EventArgs e) {
      if (_filterDate == DateTime.Today) {
        return;
      }
      _filterDate = DateTime.Today;
      // BEFORE: Only SetTasks and OnJobFilterChanged called ApplyJobFilter(); Home's
      // separate date timer never refreshed this view's materialized task list.
      // AFTER: Reclassify overdue/due-soon rows while preserving the user's filter and sort.
      // Other filters do not depend on dates, so keep their existing rows and selection.
      if (JobFilterPicker.SelectedItem is "Overdue" or "Due soon") {
        ApplyJobFilter();
      }
    }

    // Opens the editor
    private async void OnAddTaskClicked(object sender, EventArgs e) {
      await Shell.Current.GoToAsync(nameof(TaskEditorPage));
    }
  }
}
