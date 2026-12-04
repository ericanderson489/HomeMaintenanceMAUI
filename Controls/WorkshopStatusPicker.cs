using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Models.Records;

namespace HomeMaintenanceMAUI {
  /// <summary>
  /// A status picker that separates the user's requested status
  /// from the last successfully saved status.
  /// </summary>
  public class WorkshopStatusPicker : WorkshopFilterPicker {
    // Prevents programmatic selection changes from triggering saves.
    private bool _isSynchronizing;

    // Notifies the owning page or view that a status change
    // needs to be saved.
    public event EventHandler? StatusChangeRequested;

    public WorkshopStatusPicker() {
      ItemsSource = Enum.GetValues<Status>().ToList();

      SelectedIndexChanged += OnPickerSelectedIndexChanged;

      ShowStatus(DisplayStatus);
    }

    // Stores the last successfully saved status.
    public static readonly BindableProperty DisplayStatusProperty =
        BindableProperty.Create(
            nameof(DisplayStatus),
            typeof(Status),
            typeof(WorkshopStatusPicker),
            Status.Pending,
            defaultBindingMode: BindingMode.OneWay,
            propertyChanged: OnDisplayStatusChanged);

    public Status DisplayStatus {
      get { return (Status)GetValue(DisplayStatusProperty); }
      set { SetValue(DisplayStatusProperty, value); }
    }

    // Updates the picker when its bound status changes.
    private static void OnDisplayStatusChanged(
        BindableObject bindable,
        object oldValue,
        object newValue) {
      ((WorkshopStatusPicker)bindable).SynchronizeSelection();
    }

    protected override void OnHandlerChanged() {
      base.OnHandlerChanged();
      UpdateDisplayedStatus();
    }

    // Requests a save only when the user selects a different status.
    private void OnPickerSelectedIndexChanged(
        object? sender, EventArgs e) {
      if (!_isSynchronizing &&
          SelectedItem is Status selectedStatus &&
          selectedStatus != DisplayStatus) {
        StatusChangeRequested?.Invoke(this, EventArgs.Empty);
      }
    }

    // Loads the status of the task associated with this picker.
    protected override void OnBindingContextChanged() {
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

    // Displays a successfully saved status or restores the
    // previous status if saving failed.
    public void ShowStatus(Status status) {
      DisplayStatus = status;
      SynchronizeSelection();
    }

    // Synchronizes the displayed selection without requesting a save.
    private void SynchronizeSelection() {
      bool wasSynchronizing = _isSynchronizing;
      _isSynchronizing = true;

      try {
        SelectedItem = Enum.IsDefined(DisplayStatus)
            ? DisplayStatus
            : null;
      } finally {
        _isSynchronizing = wasSynchronizing;
      }
    }

    // Updates the native picker display for the current platform.
    private void UpdateDisplayedStatus() {
      SynchronizeSelection();

#if WINDOWS
            if (Handler?.PlatformView is
                Microsoft.UI.Xaml.Controls.ComboBox picker)
            {
                picker.Header = null;
                picker.PlaceholderText = DisplayStatus.ToString();
            }
#else
      Title = DisplayStatus.ToString();
#endif
    }
  }
}
