using HomeMaintenanceMAUI.Models.Records; // Added 11/11/26
using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI {
  /// <summary>Displays the Workshop task list without connecting task services.</summary>
  public partial class TasksView : ContentView {
    /// <summary>Loads the heading, filter control, and full-width empty table.</summary>
    private IReadOnlyList<TaskRecord> _sourceTasks = Array.Empty<TaskRecord>();
    public TasksView() {
      InitializeComponent();
      // Select after XAML populates Items; this only sets the displayed choice, not a task filter.
      JobFilterPicker.SelectedIndex = 0;
    }
    internal void SetTasks(IReadOnlyList<TaskRecord> tasks) {
      _sourceTasks = tasks;
      ApplyJobFilter();
    }

    private void OnJobFilterChanged(object? sender, EventArgs e) {
      ApplyJobFilter();
    }

    private void ApplyJobFilter() {
      if (JobList is null)
        return;

      IEnumerable<TaskRecord> filteredTasks = JobFilterPicker.SelectedItem as string switch {
        "All active" => _sourceTasks.Where(task =>
            !task.IsArchived && task.Status == Status.Pending),
        "Overdue" => MaintenanceReminderService.OverdueTasks(_sourceTasks),
        "Due soon" => MaintenanceReminderService.DueWithinSevenDays(_sourceTasks),
        "Completed" => _sourceTasks.Where(task =>
            !task.IsArchived && task.Status == Status.Complete),
        "Archived" => _sourceTasks.Where(task => task.IsArchived),
        _ => _sourceTasks
      };

      JobList.SetTasks(filteredTasks.ToList());
    }
    // Opens the editor
    private async void OnAddTaskClicked(object sender, EventArgs e) {
      await Shell.Current.GoToAsync(nameof(TaskEditorPage));
    }
  }
}
