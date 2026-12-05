using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI;

public partial class RenovationsView : ContentView {
  private bool _isSaving;

  public RenovationsView() {
    InitializeComponent();

    // Populate the available project statuses.
    ProjectStatusPicker.ItemsSource =
        Enum.GetValues<RenovationStatus>().ToList();

    ResetForm();
  }

  // Opens the project creation form.
  private void OnNewProjectClicked(
      object? sender, EventArgs e) {
    ResetForm();

    ProjectForm.IsVisible = true;
    NewProjectButton.IsVisible = false;
  }

  // Closes the form without saving.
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
    ProjectNameEntry.Text = string.Empty;
    DescriptionEditor.Text = string.Empty;

    StartDatePicker.Date = DateTime.Today;
    TargetDatePicker.Date = DateTime.Today;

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
    RenovationRecord project = new(
        Id: Guid.NewGuid(),
        Name: name,
        Description: description,
        StartDate: startDate,
        TargetCompletionDate: targetDate,
        Status: status,
        EstimatedCost: estimatedCost,
        ActualCost: actualCost
    );

    try {
      new AccountStore().AddRenovation(
          username, project);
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
  internal async Task ReloadProjectsAsync() {
    // Remove any previously displayed account data.
    ProjectList.Children.Clear();
    EmptyMessage.IsVisible = true;
    EmptyMessage.Text = "No renovation projects yet.";

    string? username =
        UserSession.CurrentAccount?.GetAccountUserName();

    if (username is null)
      return;

    try {
      var projects = new AccountStore()
          .LoadRenovations(username);

      ShowProjects(projects);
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
  private Border CreateProjectCard(
      RenovationRecord project) {
    VerticalStackLayout layout = new() {
      Spacing = 8
    };

    layout.Children.Add(
        CreateProjectLabel(
            project.Name, "WorkshopPageHeading", 24));

    layout.Children.Add(
        CreateProjectLabel(
            $"Status: {FormatStatus(project.Status)}"));

    layout.Children.Add(
        CreateProjectLabel(
            string.IsNullOrWhiteSpace(project.Description)
                ? "No description added."
                : project.Description));

    layout.Children.Add(
        CreateProjectLabel(
            $"Start date: {project.StartDate:MMM d, yyyy}"));

    string target = project.TargetCompletionDate
        ?.ToString("MMM d, yyyy") ?? "Not set";

    layout.Children.Add(
        CreateProjectLabel($"Target completion: {target}"));

    layout.Children.Add(
        CreateProjectLabel(
            $"Estimated cost: {project.EstimatedCost:C2}"));

    layout.Children.Add(
        CreateProjectLabel(
            $"Actual cost: {project.ActualCost:C2}"));

    Border card = new() {
      Content = layout
    };

    card.SetDynamicResource(
        VisualElement.StyleProperty, "WorkshopCard");

    card.Padding = new Thickness(20);

    return card;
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