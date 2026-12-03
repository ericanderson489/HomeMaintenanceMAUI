using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI {
  // The team's Pending/Complete choices are retained. Loading a saved value only updates
  // the display; a deliberate selection asks the owning row/details page to save it.
  /// <summary>Separates a requested status change from the last successfully saved value.</summary>
  public class WorkshopStatusPicker : WorkshopFilterPicker {
    /// <summary>Suppresses save requests while bindings or rollback synchronize selection.</summary>
    private bool _isSynchronizing;

    /// <summary>Requests that the owner save SelectedItem before accepting its new value.</summary>
    public event EventHandler? StatusChangeRequested;

    /// <summary>Loads the existing status choices and visibly selects the Pending default.</summary>
    public WorkshopStatusPicker() {
      // BEFORE:
      // ItemsSource = Enum.GetValues<Status>().ToList();
      // // SelectedIndex = Array.IndexOf(Enum.GetValues<Status>(), DisplayStatus);
      // SelectedIndexChanged += OnPickerSelectedIndexChanged;
      // WHY: Pending already equaled the property's default, so its change callback did
      // not run and details could show no selection. AFTER: Explicitly show the default.
      ItemsSource = Enum.GetValues<Status>().ToList();
      SelectedIndexChanged += OnPickerSelectedIndexChanged;
      ShowStatus(DisplayStatus);
    }
    /// <summary>Stores the saved status, independently of an unconfirmed picker selection.</summary>
    public static readonly BindableProperty DisplayStatusProperty = BindableProperty.Create(
        nameof(DisplayStatus), typeof(Status), typeof(WorkshopStatusPicker), Status.Pending,
        // BEFORE: defaultBindingMode: BindingMode.TwoWay
        // WHY: TaskRecord is immutable; assigning a control property cannot persist it.
        // AFTER: Load one way and explicitly request a save from the owning screen.
        defaultBindingMode: BindingMode.OneWay, propertyChanged: OnDisplayStatusChanged);

    /// <summary>Gets or sets the last saved status; new controls default to Pending.</summary>
    public Status DisplayStatus {
      get { return (Status)GetValue(DisplayStatusProperty); }
      set { SetValue(DisplayStatusProperty, value); }
    }

    /// <summary>Refreshes selection from a binding without requesting a database write.</summary>
    private static void OnDisplayStatusChanged(
        BindableObject bindable, object oldValue, object newValue) {
      // BEFORE (the complete executable body):
      // if (bindable is WorkshopStatusPicker picker && newValue is Status newStatus) {
      //   int targetIndex = Array.IndexOf(Enum.GetValues<Status>(), newStatus);
      //   if (picker.SelectedIndex != targetIndex) {
      //     picker.SelectedIndex = targetIndex;
      //   }
      // }
      // WHY: Programmatic selection raised the same event as user input.
      // AFTER: Synchronize under a guard, so binding/recycling cannot trigger autosave.
      ((WorkshopStatusPicker)bindable).SynchronizeSelection();
    }

    /// <summary>Applies the caption after the themed native picker has been created.</summary>
    protected override void OnHandlerChanged() {
      base.OnHandlerChanged();
      UpdateDisplayedStatus();
    }

    /// <summary>Requests persistence only for a new selection made outside synchronization.</summary>
    private void OnPickerSelectedIndexChanged(object? sender, EventArgs e) {
      // BEFORE:
      // if (SelectedIndex >= 0 && SelectedItem is Status selectedStatus) {
      //   if (DisplayStatus != selectedStatus) {
      //     DisplayStatus = selectedStatus;
      //   }
      // }
      // WHY: This only changed the control, making an unsaved value look accepted.
      // AFTER: The row/details owner saves first, then calls ShowStatus with the result.
      if (!_isSynchronizing && SelectedItem is Status selectedStatus &&
          selectedStatus != DisplayStatus) {
        StatusChangeRequested?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>Loads a row's saved status without treating recycled bindings as user edits.</summary>
    protected override void OnBindingContextChanged() {
      // BEFORE (the complete executable body):
      // base.OnBindingContextChanged();
      // if (ItemsSource == null) {
      //   ItemsSource = Enum.GetValues<Status>().ToList();
      // }
      // if (BindingContext is TaskRecord task) {
      //   DisplayStatus = task.Status;
      //   SelectedIndex = Array.IndexOf(Enum.GetValues<Status>(), task.Status);
      // }
      // WHY: Assigning selection during row binding could raise a save event.
      // AFTER: Guard the base binding update as well as the explicit task assignment.
      bool wasSynchronizing = _isSynchronizing;
      _isSynchronizing = true;
      try {
        base.OnBindingContextChanged();
        if (BindingContext is TaskRecord task) {
          ShowStatus(task.Status);
        }
      } finally {
        _isSynchronizing = wasSynchronizing;
      }
    }

    /// <summary>Accepts a saved value or restores it after a failed save, without resaving.</summary>
    /// <param name="status">The persisted status that the control should display.</param>
    public void ShowStatus(Status status) {
      DisplayStatus = status;
      // Also synchronize when the value is unchanged, including a failed-save rollback.
      SynchronizeSelection();
    }

    /// <summary>Matches selection to DisplayStatus while suppressing save requests.</summary>
    private void SynchronizeSelection() {
      bool wasSynchronizing = _isSynchronizing;
      _isSynchronizing = true;
      try {
        SelectedItem = Enum.IsDefined(DisplayStatus) ? DisplayStatus : null;
      } finally {
        _isSynchronizing = wasSynchronizing;
      }
    }

    /// <summary>Applies the saved selection and keeps the native field free of duplicate labels.</summary>
    private void UpdateDisplayedStatus() {
      SynchronizeSelection();
#if WINDOWS
      if (Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ComboBox picker) {
        picker.Header = null;
        // BEFORE: picker.PlaceholderText = null;
        // AFTER: Initialize a readable fallback from the saved status when the handler loads.
        picker.PlaceholderText = DisplayStatus.ToString();
      }
#else
      // BEFORE: Title = "Pending"; AFTER: Match the actual saved status as the prompt.
      Title = DisplayStatus.ToString();
#endif
    }
  }
}
