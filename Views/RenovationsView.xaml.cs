using System.Globalization;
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
  /// <summary>Resolves project task links using only the displayed account's tasks.</summary>
  private List<TaskRecord> _sourceTasks = new();

  /// <summary>Retains expanded cards when an inline checklist or task link is saved.</summary>
  private readonly Dictionary<Guid, bool> _projectExpansion = new();

  /// <summary>Provides a readable choice when tasks share the same name.</summary>
  private sealed record TaskLinkChoice(Guid Id, string Caption);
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
    UpdateProjectActionAvailability();
  }
  /// <summary>Opens the editor without changing saved dates or monetary precision.</summary>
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

    // BEFORE:
    // EstimatedCostEntry.Text =
    //     project.EstimatedCost.ToString("0.00");
    // ActualCostEntry.Text =
    //     project.ActualCost.ToString("0.00");
    // WHY: Creation accepted more than two decimal places. Opening this editor rounded those
    // saved values, so changing only the name could silently change both monetary amounts.
    // AFTER: Use the current culture's exact decimal representation, preserving saved precision.
    EstimatedCostEntry.Text = project.EstimatedCost.ToString(CultureInfo.CurrentCulture);
    ActualCostEntry.Text = project.ActualCost.ToString(CultureInfo.CurrentCulture);

    ProjectForm.IsVisible = true;
    NewProjectButton.IsVisible = false;
    UpdateProjectActionAvailability();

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
    UpdateProjectActionAvailability();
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
    UpdateProjectActionAvailability();

    try {
      await SaveProjectAsync();
    } finally {
      _isSaving = false;
      SaveProjectButton.IsEnabled = true;
      UpdateProjectActionAvailability();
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

  /// <summary>
  /// Reads a local number or currency amount without guessing another culture's separators.
  /// Empty fields retain the existing zero default; negative and malformed amounts are rejected.
  /// </summary>
  private static bool TryReadCost(
      string? text, out decimal cost) {
    // BEFORE:
    // cost = 0m;
    // if (string.IsNullOrWhiteSpace(text))
    //   return true;
    // return decimal.TryParse(text, out cost)
    //     && cost >= 0m;
    // WHY: Number-only parsing rejected pasted local amounts such as "$25,000.00". Decimal
    // parsing also ignores malformed digit grouping, allowing "1,23" to become 123 in en-US.
    // AFTER: Accept the current culture's currency symbol or plain numbers, then require its
    // grouping rules. Never fall back to another culture or round the accepted decimal value.
    cost = 0m;
    if (string.IsNullOrWhiteSpace(text)) {
      return true;
    }

    string input = text.Trim();
    CultureInfo culture = CultureInfo.CurrentCulture;
    NumberFormatInfo format = culture.NumberFormat;
    bool hasCurrencySymbol = format.CurrencySymbol.Length > 0 &&
        input.Contains(format.CurrencySymbol, StringComparison.Ordinal);
    NumberStyles styles = hasCurrencySymbol ? NumberStyles.Currency : NumberStyles.Number;
    if (!decimal.TryParse(input, styles, culture, out decimal parsed) || parsed < 0m ||
        !HasValidCostGrouping(input, format, hasCurrencySymbol)) {
      return false;
    }

    cost = parsed;
    return true;
  }

  /// <summary>
  /// Validates digit-group sizes after parsing has checked the local currency/sign syntax.
  /// </summary>
  private static bool HasValidCostGrouping(
      string input, NumberFormatInfo format, bool hasCurrencySymbol) {
    // NEW: No grouping validation existed before; decimal.TryParse accepts misplaced separators.
    // Strip only the already-validated local symbol and positive sign, retaining digit groups.
    string number = hasCurrencySymbol
        ? input.Replace(format.CurrencySymbol, "", StringComparison.Ordinal).Trim()
        : input;
    if (format.PositiveSign.Length > 0) {
      number = number.Replace(format.PositiveSign, "", StringComparison.Ordinal).Trim();
    }
    string decimalSeparator = hasCurrencySymbol
        ? format.CurrencyDecimalSeparator : format.NumberDecimalSeparator;
    string groupSeparator = hasCurrencySymbol
        ? format.CurrencyGroupSeparator : format.NumberGroupSeparator;
    int[] groupSizes = hasCurrencySymbol ? format.CurrencyGroupSizes : format.NumberGroupSizes;
    int decimalPosition = number.IndexOf(decimalSeparator, StringComparison.Ordinal);
    string integer = decimalPosition < 0 ? number : number[..decimalPosition];
    // A space-grouping culture can accept regular or non-breaking spaces when pasted. The
    // decimal parser above has already rejected whitespace that is invalid for that culture.
    string[] groups = groupSeparator.Length == 0
        ? [integer]
        : groupSeparator.All(char.IsWhiteSpace)
            ? integer.Split((char[]?)null, StringSplitOptions.None)
            : integer.Split(groupSeparator, StringSplitOptions.None);
    if (groups.Any(group => group.Any(character => character < '0' || character > '9'))) {
      return false;
    }
    if (groups.Length == 1) {
      return true;
    }
    if (groupSizes.Length == 0) {
      return false;
    }

    // Work from the least-significant group so cultures such as hi-IN can use 3,2,2 grouping.
    int sizeIndex = 0;
    for (int index = groups.Length - 1; index > 0; index--) {
      int requiredSize = groupSizes[sizeIndex];
      if (requiredSize == 0 || groups[index].Length != requiredSize) {
        return false;
      }
      if (sizeIndex < groupSizes.Length - 1) {
        sizeIndex++;
      }
    }
    int leadingLimit = groupSizes[sizeIndex];
    return groups[0].Length > 0 &&
        (leadingLimit == 0 || groups[0].Length <= leadingLimit);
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
      _projectExpansion.Clear();
      UpdateProjectActionAvailability();
    }

    _projectOwnerUsername = username;
    _sourceProjects.Clear();
    _sourceTasks.Clear();
    // Clear the previous account's summary.
    UpdateProjectSummary();

    ProjectList.Children.Clear();
    EmptyMessage.IsVisible = true;
    EmptyMessage.Text = "No renovation projects yet.";

    if (username is null)
      return;

    try {
      // BEFORE:
      // _sourceProjects = new AccountStore()
      //     .LoadRenovations(username);
      // WHY: Cards could not resolve linked task names/statuses or offer account-owned tasks.
      // AFTER: Load both lists for the same account; a task link never crosses accounts.
      AccountStore store = new();
      _sourceProjects = store.LoadRenovations(username);
      _sourceTasks = store.LoadTasks(username);
      foreach (Guid id in _projectExpansion.Keys
          .Except(_sourceProjects.Select(project => project.Id)).ToList()) {
        _projectExpansion.Remove(id);
      }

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
  // BEFORE:
  // private async Task SaveProjectActionAsync(
  //     RenovationRecord project,
  //     Func<AccountStore, string, RenovationRecord> saveAction) {
  // WHY: Inline checkboxes need a success result to undo an unsaved visual change.
  // AFTER: Return whether the requested action persisted, with the existing save/reload flow.
  /// <summary>
  /// Saves one card action and reports failure without replacing its saved snapshot.
  /// </summary>
  private async Task<bool> SaveProjectActionAsync(
      RenovationRecord project,
      Func<AccountStore, string, RenovationRecord> saveAction) {
    if (_isSaving || ProjectForm.IsVisible)
      return false;

    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    // Ensure the displayed project belongs to this account.
    if (username is null ||
        !string.Equals(username, _projectOwnerUsername,
            StringComparison.Ordinal))
      return false;

    _isSaving = true;
    UpdateProjectActionAvailability();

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

        return false;
      }

      await ReloadProjectsAsync();
      return true;
    } finally {
      _isSaving = false;
      UpdateProjectActionAvailability();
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
      UpdateProjectActionAvailability();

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
        UpdateProjectActionAvailability();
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

      // BEFORE:
      // IsVisible = !project.IsArchived &&
      //       project.Status != RenovationStatus.Completed
      // WHY: Saving a checklist or link rebuilt the card and lost its expanded state.
      // AFTER: Preserve an explicit choice; otherwise keep the original default.
      IsVisible = _projectExpansion.TryGetValue(project.Id, out bool expanded)
          ? expanded
          : !project.IsArchived && project.Status != RenovationStatus.Completed
    };

    Button expandButton = CreateActionButton(
        details.IsVisible ? "Hide details" : "Show details");

    expandButton.VerticalOptions = LayoutOptions.Center;

    expandButton.Clicked += (sender, e) => {
      details.IsVisible = !details.IsVisible;
      _projectExpansion[project.Id] = details.IsVisible;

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

    // Added project planning controls; task status and project status remain independent.
    details.Children.Add(CreateLinkedTasksSection(project));
    details.Children.Add(CreateChecklistSection(project));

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

    // NEW: Deletion removes the project/checklist permanently; it never changes IsArchived.
    Button deleteButton = CreateActionButton("Delete permanently");
    deleteButton.Clicked += async (sender, e) => await DeleteProjectAsync(project);
    actions.Children.Add(deleteButton);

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
  /// <summary>Disables card mutations while a form or another card operation is active.</summary>
  private void UpdateProjectActionAvailability() {
    // BEFORE: SaveProjectButton.IsEnabled = false;
    // Only the form's save control was disabled; card controls remained interactive.
    // WHY: Inline edits could otherwise leave a form holding an older project snapshot.
    // AFTER: Keep card edits separate from form editing and serialize all project writes.
    ProjectList.IsEnabled = !_isSaving && !ProjectForm.IsVisible;
    NewProjectButton.IsEnabled = !_isSaving;
  }

  /// <summary>
  /// Confirms a destructive action and checks the account again after the dialog.
  /// </summary>
  private async Task<bool> ConfirmProjectActionAsync(
      string title, string message, string accept) {
    if (_isSaving || ProjectForm.IsVisible) {
      return false;
    }

    string? username = UserSession.CurrentAccount?.GetAccountUserName();
    if (username is null || !string.Equals(
        username, _projectOwnerUsername, StringComparison.Ordinal)) {
      return false;
    }

    _isSaving = true;
    UpdateProjectActionAvailability();
    try {
      bool confirmed = await Shell.Current.DisplayAlert(title, message, accept, "Cancel");
      return confirmed && string.Equals(
          username, UserSession.CurrentAccount?.GetAccountUserName(), StringComparison.Ordinal);
    } finally {
      _isSaving = false;
      UpdateProjectActionAvailability();
    }
  }

  /// <summary>
  /// Permanently removes a confirmed project without archiving or deleting linked tasks.
  /// </summary>
  private async Task DeleteProjectAsync(RenovationRecord project) {
    if (!await ConfirmProjectActionAsync(
        "Delete project permanently?",
        $"Delete '{project.Name}' and its checklist? This cannot be undone. " +
        "The project will not go to the archive. Linked maintenance tasks will remain.",
        "Delete permanently")) {
      return;
    }

    await SaveProjectActionAsync(project, (store, username) => {
      store.DeleteRenovation(username, project);
      return project;
    });
  }

  /// <summary>
  /// Persists only a project's requested checklist/link edit through the existing store.
  /// </summary>
  private Task<bool> SaveProjectContentsAsync(
      RenovationRecord project, RenovationRecord edited) {
    if (project.IsArchived) {
      return Task.FromResult(false);
    }

    return SaveProjectActionAsync(project,
        (store, username) => store.UpdateRenovation(username, project, edited));
  }

  /// <summary>
  /// Builds existing task links and an account-specific task picker for one project.
  /// </summary>
  private VerticalStackLayout CreateLinkedTasksSection(RenovationRecord project) {
    VerticalStackLayout section = new() { Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
    section.Children.Add(CreateProjectLabel("Linked maintenance tasks", "WorkshopPageHeading", 22));
    List<Guid> linkedIds = project.LinkedTaskIds ?? new();
    if (linkedIds.Count == 0) {
      section.Children.Add(CreateProjectLabel("No maintenance tasks linked yet."));
    }

    foreach (Guid taskId in linkedIds) {
      TaskRecord? task = _sourceTasks.FirstOrDefault(candidate => candidate.Id == taskId);
      Grid row = new() { ColumnDefinitions = Columns(GridLength.Star, GridLength.Auto) };
      string caption = task is null
          ? "Task no longer available"
          : $"{task.Name} · {task.Status} · Due {task.DueDate:MMM d, yyyy}" +
              (task.IsArchived ? " · Archived" : "");
      row.Add(CreateProjectLabel(caption), 0, 0);
      // BEFORE:
      // FlexLayout actions = new() {
      //   Direction = Microsoft.Maui.Layouts.FlexDirection.Row,
      //   Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap
      // };
      // WHY: Wrapping inside an Auto-width grid column clipped the native Open task border.
      // AFTER: Measure the action column as a vertical stack so each button receives its width.
      VerticalStackLayout actions = new() { Spacing = 0 };
      if (task is not null) {
        Button open = CreateActionButton("Open task");
        open.Clicked += async (sender, e) => await OpenLinkedTaskAsync(taskId);
        actions.Children.Add(open);
      }
      if (!project.IsArchived) {
        Button unlink = CreateActionButton("Unlink");
        unlink.Clicked += async (sender, e) => await SaveProjectContentsAsync(
            project, project with { LinkedTaskIds = linkedIds.Where(id => id != taskId).ToList() });
        actions.Children.Add(unlink);
      }
      row.Add(actions, 1, 0);
      section.Children.Add(row);
    }

    if (!project.IsArchived) {
      List<TaskLinkChoice> choices = _sourceTasks
          .Where(task => !task.IsArchived && !linkedIds.Contains(task.Id))
          .OrderBy(task => task.Name, StringComparer.CurrentCultureIgnoreCase)
          .ThenBy(task => task.DueDate)
          .Select(task => new TaskLinkChoice(task.Id,
              $"{task.Name} · {task.Status} · {task.DueDate:MMM d, yyyy}"))
          .ToList();
      if (choices.Count == 0) {
        section.Children.Add(CreateProjectLabel(
            "No additional tasks to link. Create a maintenance task in Tasks first."));
      } else {
        Grid addRow = new() { ColumnDefinitions = Columns(GridLength.Star, GridLength.Auto) };
        WorkshopFilterPicker picker = new() {
          ItemsSource = choices,
          ItemDisplayBinding = new Binding(nameof(TaskLinkChoice.Caption)),
          Title = "Choose a maintenance task",
          AutomationId = $"LinkTaskPicker-{project.Id}"
        };
        picker.SetDynamicResource(VisualElement.StyleProperty, "WorkshopPicker");
        SemanticProperties.SetDescription(picker, "Maintenance task to link to this renovation");
        Button link = CreateActionButton("Link task");
        link.IsEnabled = false;
        picker.SelectedIndexChanged += (sender, e) => {
          link.IsEnabled = picker.SelectedItem is TaskLinkChoice;
        };
        link.Clicked += async (sender, e) => {
          if (picker.SelectedItem is TaskLinkChoice choice) {
            await SaveProjectContentsAsync(project,
                project with { LinkedTaskIds = [.. linkedIds, choice.Id] });
          }
        };
        addRow.Add(picker, 0, 0);
        addRow.Add(link, 1, 0);
        section.Children.Add(addRow);
      }
    }
    return section;
  }

  /// <summary>
  /// Opens the latest saved linked task without assuming it still exists or is active.
  /// </summary>
  private async Task OpenLinkedTaskAsync(Guid taskId) {
    if (_isSaving || ProjectForm.IsVisible) {
      return;
    }
    string? username = UserSession.CurrentAccount?.GetAccountUserName();
    if (username is null || !string.Equals(
        username, _projectOwnerUsername, StringComparison.Ordinal)) {
      return;
    }

    _isSaving = true;
    UpdateProjectActionAvailability();
    try {
      TaskRecord? task = new AccountStore().LoadTasks(username)
          .SingleOrDefault(candidate => candidate.Id == taskId);
      if (task is null) {
        await Shell.Current.DisplayAlert(
            "Task unavailable", "This task was deleted. The project will be refreshed.", "OK");
        await ReloadProjectsAsync();
        return;
      }
      TaskDetailsPage details = new(task);
      details.TasksChanged += async () => await ReloadProjectsAsync();
      await Navigation.PushAsync(details);
    } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
        InvalidDataException or InvalidOperationException or ArgumentException) {
      System.Diagnostics.Debug.WriteLine($"Unable to open linked task: {ex}");
      await Shell.Current.DisplayAlert(
          "Task unavailable", "The linked task could not be loaded. Please try again.", "OK");
    } finally {
      _isSaving = false;
      UpdateProjectActionAvailability();
    }
  }

  /// <summary>
  /// Shows independent checklist steps and saves each requested completion change.
  /// </summary>
  private VerticalStackLayout CreateChecklistSection(RenovationRecord project) {
    List<RenovationChecklistItem> items = project.Checklist ?? new();
    VerticalStackLayout section = new() { Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
    section.Children.Add(CreateProjectLabel(
        $"Checklist · {items.Count(item => item.IsComplete)} of {items.Count} complete",
        "WorkshopPageHeading", 22));
    if (items.Count == 0) {
      section.Children.Add(CreateProjectLabel("No checklist items yet."));
    }
    foreach (RenovationChecklistItem item in items) {
      Grid row = new() {
        ColumnDefinitions = Columns(GridLength.Auto, GridLength.Star, GridLength.Auto)
      };
      CheckBox complete = new() {
        IsChecked = item.IsComplete,
        IsEnabled = !project.IsArchived,
        AutomationId = $"ChecklistItem-{item.Id}"
      };
      complete.SetDynamicResource(CheckBox.ColorProperty, "WorkshopGold");
      SemanticProperties.SetDescription(complete, $"Complete checklist item: {item.Title}");
      bool restoringSelection = false;
      complete.CheckedChanged += async (sender, e) => {
        if (restoringSelection || e.Value == item.IsComplete) {
          return;
        }
        List<RenovationChecklistItem> editedItems = items
            .Select(saved => saved.Id == item.Id ? saved with { IsComplete = e.Value } : saved)
            .ToList();
        bool wasSaved = await SaveProjectContentsAsync(
            project, project with { Checklist = editedItems });
        if (!wasSaved) {
          restoringSelection = true;
          complete.IsChecked = item.IsComplete;
          restoringSelection = false;
        }
      };
      row.Add(complete, 0, 0);
      Label title = CreateProjectLabel(item.Title);
      title.VerticalOptions = LayoutOptions.Center;
      row.Add(title, 1, 0);
      if (!project.IsArchived) {
        Button remove = CreateActionButton("Remove");
        remove.Clicked += async (sender, e) => {
          if (await ConfirmProjectActionAsync("Remove checklist item?",
              $"Remove '{item.Title}'? This cannot be undone.", "Remove")) {
            await SaveProjectContentsAsync(project,
                project with { Checklist = items.Where(saved => saved.Id != item.Id).ToList() });
          }
        };
        row.Add(remove, 2, 0);
      }
      section.Children.Add(row);
    }

    if (!project.IsArchived) {
      Grid addRow = new() { ColumnDefinitions = Columns(GridLength.Star, GridLength.Auto) };
      Entry entry = new() {
        Placeholder = "Add a checklist item",
        AutomationId = $"ChecklistEntry-{project.Id}"
      };
      entry.SetDynamicResource(VisualElement.StyleProperty, "WorkshopEntry");
      Button add = CreateActionButton("Add item");
      add.IsEnabled = false;
      entry.TextChanged += (sender, e) => {
        add.IsEnabled = !string.IsNullOrWhiteSpace(e.NewTextValue);
      };
      add.Clicked += async (sender, e) => {
        string title = entry.Text?.Trim() ?? "";
        if (title.Length > 0) {
          await SaveProjectContentsAsync(project, project with {
            Checklist = [.. items, new RenovationChecklistItem(Guid.NewGuid(), title)]
          });
        }
      };
      addRow.Add(entry, 0, 0);
      addRow.Add(add, 1, 0);
      section.Children.Add(addRow);
    }
    return section;
  }

  /// <summary>Creates flexible card rows without imposing fixed desktop-only widths.</summary>
  private static ColumnDefinitionCollection Columns(params GridLength[] widths) {
    ColumnDefinitionCollection columns = new();
    foreach (GridLength width in widths) {
      columns.Add(new ColumnDefinition { Width = width });
    }
    return columns;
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
