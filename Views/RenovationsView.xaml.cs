using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI;

public partial class RenovationsView : ContentView {
  private bool _isSaving;
  // The original project being edited.
  // Null indicates that a new project is being created.
  private RenovationRecord? _editingProject;

  // Stores the account that owns the displayed projects.
  private string? _projectOwnerUsername;

  // Stores the account that opened the form.
  private string? _formOwnerUsername;

  // Stores all loaded projects for filtering.
  private List<RenovationRecord> _sourceProjects = new();
  public RenovationsView() {
    InitializeComponent();

    // Populate the available project statuses.
    ProjectStatusPicker.ItemsSource =
        Enum.GetValues<RenovationStatus>().ToList();

    // Populate the project filters.
    ProjectFilterPicker.ItemsSource = new List<string>
{
    "Active projects",
    "All projects",
    "Planned",
    "In progress",
    "Completed",
    "Archived"
};

    // Default to displaying unfinished projects.
    ProjectFilterPicker.SelectedIndex = 0;

    ResetForm();
  }

  // Opens the project creation form.
  private void OnNewProjectClicked(
    object? sender, EventArgs e) {
    if (_isSaving || ProjectForm.IsVisible)
      return;

    ResetForm();

    _formOwnerUsername =
        UserSession.CurrentAccount?.GetAccountUserName();

    if (_formOwnerUsername is null)
      return;

    ProjectForm.IsVisible = true;
    NewProjectButton.IsVisible = false;
  }
  // Opens the existing form with a project's saved values.
  private async Task EditProjectAsync(
      RenovationRecord project) {
    if (_isSaving || ProjectForm.IsVisible)
      return;

    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    if (username is null ||
        !string.Equals(username, _projectOwnerUsername,
            StringComparison.Ordinal))
      return;

    ResetForm();

    // Retain the original record for the update operation.
    _editingProject = project;
    _formOwnerUsername = username;

    ProjectFormHeading.Text = "Edit renovation project";
    SaveProjectButton.Text = "Save changes";

    // Populate the form with the existing project data.
    ProjectNameEntry.Text = project.Name;
    DescriptionEditor.Text = project.Description;

    // BEFORE: StartDatePicker.Date = project.StartDate;
    // WHY: A today-only minimum would silently replace an existing historical start date.
    // AFTER: Lower the minimum before loading that date; save validation rejects other past dates.
    DateTime today = DateTime.Today;
    StartDatePicker.MinimumDate =
        project.StartDate.Date < today ? project.StartDate.Date : today;
    StartDatePicker.Date = project.StartDate;

    HasTargetDateCheckBox.IsChecked =
        project.TargetCompletionDate.HasValue;

    // BEFORE:
    // TargetDatePicker.Date =
    //     project.TargetCompletionDate ?? project.StartDate;
    // WHY: An old project's start could prefill a new target in the past. A today-only minimum
    // would also silently replace an existing historical target before the user saved.
    // AFTER: Keep a saved target intact; otherwise suggest today or the future start date.
    TargetDatePicker.MinimumDate =
        project.TargetCompletionDate is DateTime savedTarget && savedTarget.Date < today
            ? savedTarget.Date : today;
    TargetDatePicker.Date = project.TargetCompletionDate ??
        (project.StartDate.Date > today ? project.StartDate.Date : today);

    TargetDatePicker.IsVisible =
        project.TargetCompletionDate.HasValue;

    ProjectStatusPicker.SelectedItem = project.Status;

    EstimatedCostEntry.Text =
        project.EstimatedCost.ToString("0.00");

    ActualCostEntry.Text =
        project.ActualCost.ToString("0.00");

    ProjectForm.IsVisible = true;
    NewProjectButton.IsVisible = false;

    // Scroll back to the form.
    await RenovationsScroll.ScrollToAsync(
        ProjectForm,
        ScrollToPosition.Start,
        true);
  }
  // Closes the creation or editing form without saving.
  private void OnCancelClicked(
      object? sender, EventArgs e) {
    if (_isSaving)
      return;

    ResetForm();

    ProjectForm.IsVisible = false;
    NewProjectButton.IsVisible = true;
  }
  // Shows the optional completion date picker.
  private void OnTargetDateChanged(
      object? sender, CheckedChangedEventArgs e) {
    TargetDatePicker.IsVisible = e.Value;
  }

  // Restores the default form values.
  private void ResetForm() {
    _editingProject = null;
    _formOwnerUsername = null;

    ProjectFormHeading.Text = "New renovation project";
    SaveProjectButton.Text = "Create project";
    ProjectNameEntry.Text = string.Empty;
    DescriptionEditor.Text = string.Empty;

    // BEFORE:
    // StartDatePicker.Date = DateTime.Today;
    // TargetDatePicker.Date = DateTime.Today;
    // WHY: Setting a default did not prevent past choices or reset historical edit minimums.
    // AFTER: Refresh both minimums and defaults whenever a fresh form is opened or reset.
    DateTime today = DateTime.Today;
    StartDatePicker.MinimumDate = today;
    TargetDatePicker.MinimumDate = today;
    StartDatePicker.Date = today;
    TargetDatePicker.Date = today;

    HasTargetDateCheckBox.IsChecked = false;
    TargetDatePicker.IsVisible = false;

    ProjectStatusPicker.SelectedItem =
        RenovationStatus.Planned;

    EstimatedCostEntry.Text = string.Empty;
    ActualCostEntry.Text = string.Empty;
  }

  // Creates and saves a renovation project.
  private async void OnSaveProjectClicked(
      object? sender, EventArgs e) {
    if (_isSaving)
      return;

    _isSaving = true;
    SaveProjectButton.IsEnabled = false;

    try {
      await SaveProjectAsync();
    } finally {
      _isSaving = false;
      SaveProjectButton.IsEnabled = true;
    }
  }

  // Validates the form and saves the project.
  private async Task SaveProjectAsync() {
    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    if (username is null) {
      await Shell.Current.DisplayAlert(
          "Account unavailable",
          "Please sign in again.",
          "OK");

      return;
    }
    // Ensure the account has not changed since opening the form.
    if (!string.Equals(username, _formOwnerUsername,
            StringComparison.Ordinal)) {
      await Shell.Current.DisplayAlert(
          "Account changed",
          "Reopen the project form before saving.",
          "OK");

      return;
    }
    string name =
        ProjectNameEntry.Text?.Trim() ?? "";

    string description =
        DescriptionEditor.Text?.Trim() ?? "";

    // Require a project name.
    if (string.IsNullOrWhiteSpace(name)) {
      await Shell.Current.DisplayAlert(
          "Missing information",
          "Enter a project name.",
          "OK");

      return;
    }

    // Validate both monetary fields.
    if (!TryReadCost(
            EstimatedCostEntry.Text,
            out decimal estimatedCost) ||
        !TryReadCost(
            ActualCostEntry.Text,
            out decimal actualCost)) {
      await Shell.Current.DisplayAlert(
          "Invalid cost",
          "Enter valid, non-negative cost amounts.",
          "OK");

      return;
    }

    DateTime startDate = StartDatePicker.Date;

    DateTime? targetDate =
        HasTargetDateCheckBox.IsChecked
            ? TargetDatePicker.Date
            : null;

    // BEFORE: The only date guard was the ordering check retained below:
    // if (targetDate.HasValue &&
    //     targetDate.Value.Date < startDate.Date) {
    // WHY: Two dates in the past passed that check. Picker minimums can also become stale
    // while a form stays open overnight, and historical edits must keep their original dates.
    // AFTER: Check today's date at save time and reject new/changed past dates, while allowing
    // each unchanged saved date. Storage, completion timestamps, and archive actions are intact.
    DateTime today = DateTime.Today;
    if (startDate.Date < today &&
        startDate.Date != _editingProject?.StartDate.Date) {
      await Shell.Current.DisplayAlert(
          "Invalid start date",
          "Choose today or a future start date. An existing past start date may stay unchanged.",
          "OK");

      return;
    }

    if (targetDate.HasValue && targetDate.Value.Date < today &&
        targetDate.Value.Date != _editingProject?.TargetCompletionDate?.Date) {
      await Shell.Current.DisplayAlert(
          "Invalid target completion date",
          "Choose today or a future target date. An existing past target date may stay unchanged.",
          "OK");

      return;
    }

    // A completion date cannot precede the start.
    if (targetDate.HasValue &&
        targetDate.Value.Date < startDate.Date) {
      await Shell.Current.DisplayAlert(
          "Invalid date",
          "The completion date cannot precede the start date.",
          "OK");

      return;
    }

    if (ProjectStatusPicker.SelectedItem
        is not RenovationStatus status) {
      await Shell.Current.DisplayAlert(
          "Missing status",
          "Select a project status.",
          "OK");

      return;
    }

    // Construct the record that will be saved.
    // Create a new record or copy the existing project.
    RenovationRecord project = _editingProject is null
        ? new RenovationRecord(
            Id: Guid.NewGuid(),
            Name: name,
            Description: description,
            StartDate: startDate,
            TargetCompletionDate: targetDate,
            Status: status,
            EstimatedCost: estimatedCost,
            ActualCost: actualCost)
        : _editingProject with {
          Name = name,
          Description = description,
          StartDate = startDate,
          TargetCompletionDate = targetDate,
          Status = status,
          EstimatedCost = estimatedCost,
          ActualCost = actualCost
        };

    try {
      AccountStore store = new();

      if (_editingProject is null) {
        // Save a newly created project.
        store.AddRenovation(username, project);
      } else {
        // Update an existing project.
        store.UpdateRenovation(
            username, _editingProject, project);
      }
    } catch (Exception ex) when (
          ex is IOException or
          UnauthorizedAccessException or
          InvalidDataException or
          InvalidOperationException or
          ArgumentException) {
      System.Diagnostics.Debug.WriteLine(
          $"Unable to save renovation: {ex}");

      await Shell.Current.DisplayAlert(
          "Project not saved",
          "The renovation could not be saved.",
          "OK");

      return;
    }

    // Only clear the form after a successful save.
    ResetForm();

    ProjectForm.IsVisible = false;
    NewProjectButton.IsVisible = true;

    // Reload the latest records from disk.
    await ReloadProjectsAsync();
  }

  // Empty cost fields default to zero.
  private static bool TryReadCost(
      string? text, out decimal cost) {
    cost = 0m;

    if (string.IsNullOrWhiteSpace(text))
      return true;

    return decimal.TryParse(text, out cost)
        && cost >= 0m;
  }

  // Loads projects belonging to the signed-in account.
  // Loads projects belonging to the signed-in account.
  internal async Task ReloadProjectsAsync() {
    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    // Clear the form if the signed-in account has changed.
    if (!string.Equals(username, _projectOwnerUsername,
            StringComparison.Ordinal)) {
      ResetForm();
      ProjectForm.IsVisible = false;
      NewProjectButton.IsVisible = true;
    }

    _projectOwnerUsername = username;
    _sourceProjects.Clear();
    // Clear the previous account's summary.
    UpdateProjectSummary();

    ProjectList.Children.Clear();
    EmptyMessage.IsVisible = true;
    EmptyMessage.Text = "No renovation projects yet.";

    if (username is null)
      return;

    try {
      _sourceProjects = new AccountStore()
    .LoadRenovations(username);

      UpdateProjectSummary();
      ApplyProjectFilter();

      ApplyProjectFilter();
    } catch (Exception ex) when (
          ex is IOException or
          UnauthorizedAccessException or
          InvalidDataException) {
      EmptyMessage.Text =
          "Unable to load renovation projects.";

      System.Diagnostics.Debug.WriteLine(
          $"Unable to load renovations: {ex}");

      await Shell.Current.DisplayAlert(
          "Projects unavailable",
          "The saved renovation projects could not be loaded.",
          "OK");
    }
  }
  // Filters the projects without changing saved data.
  // Filters the projects without changing saved data.
  private void ApplyProjectFilter() {
    IEnumerable<RenovationRecord> filtered =
        ProjectFilterPicker.SelectedIndex switch {
          // All non-archived projects.
          1 => _sourceProjects.Where(project =>
              !project.IsArchived),

          // Planned projects.
          2 => _sourceProjects.Where(project =>
              !project.IsArchived &&
              project.Status == RenovationStatus.Planned),

          // Projects currently in progress.
          3 => _sourceProjects.Where(project =>
              !project.IsArchived &&
              project.Status == RenovationStatus.InProgress),

          // Completed projects.
          4 => _sourceProjects.Where(project =>
              !project.IsArchived &&
              project.Status == RenovationStatus.Completed),

          // Archived projects.
          5 => _sourceProjects.Where(project =>
              project.IsArchived),

          // Active projects (default).
          _ => _sourceProjects.Where(project =>
              !project.IsArchived &&
              project.Status != RenovationStatus.Completed)
        };

    EmptyMessage.Text =
        ProjectFilterPicker.SelectedIndex switch {
          0 => "No active renovation projects.",
          4 => "No completed renovation projects.",
          5 => "No archived renovation projects.",
          _ => "No renovation projects match this filter."
        };

    ShowProjects(filtered);
  }
  // Updates the summary using all loaded projects.
  private void UpdateProjectSummary() {
    int planned = _sourceProjects.Count(project =>
        !project.IsArchived &&
        project.Status == RenovationStatus.Planned);

    int inProgress = _sourceProjects.Count(project =>
        !project.IsArchived &&
        project.Status == RenovationStatus.InProgress);

    int completed = _sourceProjects.Count(project =>
        !project.IsArchived &&
        project.Status == RenovationStatus.Completed);

    int archived = _sourceProjects.Count(project =>
        project.IsArchived);

    PlannedSummaryButton.Text = $"Planned: {planned}";
    InProgressSummaryButton.Text = $"In progress: {inProgress}";
    CompletedSummaryButton.Text = $"Completed: {completed}";
    ArchivedSummaryButton.Text = $"Archived: {archived}";
  }

  // Selects a filter when a summary button is clicked.
  private void OnSummaryFilterClicked(
      object? sender, EventArgs e) {
    if (sender is Button button &&
        int.TryParse(
            button.CommandParameter?.ToString(),
            out int filterIndex)) {
      ProjectFilterPicker.SelectedIndex = filterIndex;
    }
  }
  // Saves a status or archive change from a project card.
  private async Task SaveProjectActionAsync(
      RenovationRecord project,
      Func<AccountStore, string, RenovationRecord> saveAction) {
    if (_isSaving || ProjectForm.IsVisible)
      return;

    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    // Ensure the displayed project belongs to this account.
    if (username is null ||
        !string.Equals(username, _projectOwnerUsername,
            StringComparison.Ordinal))
      return;

    _isSaving = true;

    try {
      try {
        AccountStore store = new();

        saveAction(store, username);
      } catch (Exception ex) when (
            ex is IOException or
            UnauthorizedAccessException or
            InvalidDataException or
            InvalidOperationException or
            ArgumentException) {
        System.Diagnostics.Debug.WriteLine(
            $"Unable to update {project.Name}: {ex}");

        await Shell.Current.DisplayAlert(
            "Project not updated",
            "The renovation could not be updated.",
            "OK");

        return;
      }

      await ReloadProjectsAsync();
    } finally {
      _isSaving = false;
    }
  }
  // Marks a project complete or reopens it.
  private Task ChangeProjectStatusAsync(
      RenovationRecord project) {
    RenovationStatus newStatus =
        project.Status == RenovationStatus.Completed
            ? RenovationStatus.InProgress
            : RenovationStatus.Completed;

    return SaveProjectActionAsync(
        project,
        (store, username) =>
            store.UpdateRenovationStatus(
                username, project, newStatus));
  }
  // Archives a project or restores it to the regular list.
  // Archives or restores an existing project.
  private async Task ChangeProjectArchiveAsync(
      RenovationRecord project) {
    if (_isSaving || ProjectForm.IsVisible)
      return;

    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    if (username is null ||
        !string.Equals(username, _projectOwnerUsername,
            StringComparison.Ordinal))
      return;

    // Confirm before archiving a project.
    if (!project.IsArchived) {
      _isSaving = true;

      try {
        bool confirmed = await Shell.Current.DisplayAlert(
            "Archive project?",
            $"Archive '{project.Name}'?\n\n" +
            "You can view and restore it using the Archived filter.",
            "Archive",
            "Cancel");

        if (!confirmed)
          return;
      } finally {
        _isSaving = false;
      }
    }

    // Verify the account did not change during confirmation.
    if (!string.Equals(
        username,
        UserSession.CurrentAccount?.GetAccountUserName(),
        StringComparison.Ordinal))
      return;

    await SaveProjectActionAsync(
        project,
        (store, accountUsername) =>
            store.SetRenovationArchived(
                accountUsername,
                project,
                !project.IsArchived));
  }
  private void OnProjectFilterChanged(
    object? sender, EventArgs e) {
    if (ProjectList is null || EmptyMessage is null)
      return;

    ApplyProjectFilter();
  }
  // Displays the saved renovation projects.
  private void ShowProjects(
      IEnumerable<RenovationRecord> projects) {
    ProjectList.Children.Clear();

    var orderedProjects = projects
        .OrderBy(project => project.StartDate)
        .ToList();

    EmptyMessage.IsVisible =
        orderedProjects.Count == 0;

    foreach (RenovationRecord project in orderedProjects) {
      ProjectList.Children.Add(
          CreateProjectCard(project));
    }
  }

  // Creates a visual card for one renovation project.
  // Creates a collapsible card for one renovation project.
  private Border CreateProjectCard(
      RenovationRecord project) {
    // Main container for the entire card.
    VerticalStackLayout layout = new() {
      Spacing = 8
    };

    // Header remains visible when the card is collapsed.
    Grid header = new() {
      ColumnSpacing = 12,
      ColumnDefinitions =
        {
            new ColumnDefinition
            {
                Width = GridLength.Star
            },
            new ColumnDefinition
            {
                Width = GridLength.Auto
            }
        }
    };

    VerticalStackLayout heading = new() {
      Spacing = 4
    };

    heading.Children.Add(
        CreateProjectLabel(
            project.Name, "WorkshopPageHeading", 24));

    heading.Children.Add(
        CreateProjectLabel(
            $"Status: {FormatStatus(project.Status)}"));

    // Details can be expanded or collapsed.
    VerticalStackLayout details = new() {
      Spacing = 8,

      // Completed and archived projects start collapsed.
      IsVisible = !project.IsArchived &&
            project.Status != RenovationStatus.Completed
    };

    Button expandButton = CreateActionButton(
        details.IsVisible ? "Hide details" : "Show details");

    expandButton.VerticalOptions = LayoutOptions.Center;

    expandButton.Clicked += (sender, e) => {
      details.IsVisible = !details.IsVisible;

      expandButton.Text = details.IsVisible
          ? "Hide details"
          : "Show details";
    };

    // Position the heading and expand button.
    header.Add(heading, 0, 0);
    header.Add(expandButton, 1, 0);

    layout.Children.Add(header);

    // Project description.
    details.Children.Add(
        CreateProjectLabel(
            string.IsNullOrWhiteSpace(project.Description)
                ? "No description added."
                : project.Description));

    // Project dates.
    details.Children.Add(
        CreateProjectLabel(
            $"Start date: {project.StartDate:MMM d, yyyy}"));

    string target = project.TargetCompletionDate
        ?.ToString("MMM d, yyyy") ?? "Not set";

    details.Children.Add(
        CreateProjectLabel(
            $"Target completion: {target}"));

    // Project costs.
    details.Children.Add(
        CreateProjectLabel(
            $"Estimated cost: {project.EstimatedCost:C2}"));

    details.Children.Add(
        CreateProjectLabel(
            $"Actual cost: {project.ActualCost:C2}"));
    // Calculate the remaining project budget.
    decimal remainingBudget =
        project.EstimatedCost - project.ActualCost;

    if (project.EstimatedCost == 0m) {
      details.Children.Add(
          CreateProjectLabel("Budget: No estimate set"));
    } else {
      string budgetText = remainingBudget >= 0m
          ? $"Remaining budget: {remainingBudget:C2}"
          : $"Over budget: {Math.Abs(remainingBudget):C2}";

      Label budgetLabel = CreateProjectLabel(budgetText);

      budgetLabel.FontAttributes = FontAttributes.Bold;

      // Use colors appropriate for both application themes.
      budgetLabel.SetAppThemeColor(
          Label.TextColorProperty,
          remainingBudget >= 0m
              ? Color.FromArgb("#166534")
              : Color.FromArgb("#B91C1C"),
          remainingBudget >= 0m
              ? Color.FromArgb("#86EFAC")
              : Color.FromArgb("#FCA5A5"));

      details.Children.Add(budgetLabel);
    }
    // Display the completion date if available.
    if (project.CompletedAt.HasValue) {
      details.Children.Add(
          CreateProjectLabel(
              $"Marked complete: " +
              $"{project.CompletedAt.Value.ToLocalTime():MMM d, yyyy}"));
    }

    // Create the project action buttons.
    FlexLayout actions = new() {
      Direction = Microsoft.Maui.Layouts.FlexDirection.Row,
      Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap
    };

    // Archived projects are read-only until restored.
    if (!project.IsArchived) {
      Button editButton = CreateActionButton("Edit");

      editButton.Clicked += async (sender, e) =>
          await EditProjectAsync(project);

      actions.Children.Add(editButton);

      string statusText =
          project.Status == RenovationStatus.Completed
              ? "Reopen"
              : "Mark complete";

      Button statusButton =
          CreateActionButton(statusText);

      statusButton.Clicked += async (sender, e) =>
          await ChangeProjectStatusAsync(project);

      actions.Children.Add(statusButton);
    }

    // Archive or restore the project.
    Button archiveButton = CreateActionButton(
        project.IsArchived ? "Restore" : "Archive");

    archiveButton.Clicked += async (sender, e) =>
        await ChangeProjectArchiveAsync(project);

    actions.Children.Add(archiveButton);

    // Add the action buttons to the collapsible section.
    details.Children.Add(actions);

    // Add the details below the header.
    layout.Children.Add(details);

    Border card = new() {
      Content = layout
    };

    card.SetDynamicResource(
        VisualElement.StyleProperty, "WorkshopCard");

    card.Padding = new Thickness(20);

    return card;
  }
  // Creates a button using the existing Workshop theme.
  private Button CreateActionButton(string text) {
    Button button = new() {
      Text = text,
      Margin = new Thickness(0, 4, 8, 4)
    };

    button.SetDynamicResource(
        VisualElement.StyleProperty,
        "WorkshopButton");

    return button;
  }
  // Creates labels using the existing Workshop styles.
  private Label CreateProjectLabel(
      string text,
      string style = "WorkshopLabel",
      double? fontSize = null) {
    Label label = new() {
      Text = text,
      LineBreakMode = LineBreakMode.WordWrap
    };

    label.SetDynamicResource(
        VisualElement.StyleProperty, style);

    if (fontSize.HasValue)
      label.FontSize = fontSize.Value;

    return label;
  }

  // Formats enum values for display.
  private static string FormatStatus(
      RenovationStatus status) {
    return status == RenovationStatus.InProgress
        ? "In progress"
        : status.ToString();
  }
}
