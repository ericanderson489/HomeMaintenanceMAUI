using HomeMaintenanceMAUI.Models;
using HomeMaintenanceMAUI.Services;

namespace HomeMaintenanceMAUI;

/// <summary>Creates accounts with guarded validation, storage, and navigation.</summary>
public partial class CreateAccountPage : ContentPage {
  /// <summary>Uses the shared normalized account lookup and atomic registration store.</summary>
  private readonly AccountStore accountStore = new();
  /// <summary>Serializes validation, creation, dialogs, and completion navigation.</summary>
  private bool _isSubmitting;
  /// <summary>Prevents repeated Back navigation while a page transition is pending.</summary>
  private bool _isGoingBack;

  /// <summary>Creates the existing registration controls.</summary>
  public CreateAccountPage() {
    InitializeComponent();
  }

  /// <summary>Discards unsaved fields and returns once when registration is idle.</summary>
  private async void OnBackToLoginClicked(object sender, EventArgs e) {
    // BEFORE: await Shell.Current.GoToAsync("..");
    // AFTER: Prevent repeated Back or Back during a pending save/success dialog.
    if (_isSubmitting || _isGoingBack || Shell.Current.CurrentPage != this) {
      return;
    }
    _isGoingBack = true;
    try {
      await Shell.Current.GoToAsync("..");
    } catch (Exception ex) {
      System.Diagnostics.Debug.WriteLine($"Registration Back failed: {ex.GetType().Name}");
      await ShowRegistrationErrorAsync("Navigation Error", "Unable to return to sign in.");
    } finally {
      _isGoingBack = false;
    }
  }

  /// <summary>Validates and atomically creates one account per explicit submission.</summary>
  private async void OnCreateAccountClicked(object sender, EventArgs e) {
    // BEFORE: string firstName = FirstNameEntry.Text?.Trim() ?? "";
    // WHY: No guard covered validation dialogs, saving, or return navigation.
    // AFTER: Repeated submissions are ignored until the complete operation finishes.
    if (_isSubmitting || _isGoingBack || Shell.Current.CurrentPage != this) {
      return;
    }
    _isSubmitting = true;
    try {
      string firstName = FirstNameEntry.Text?.Trim() ?? "";
      string lastName = LastNameEntry.Text?.Trim() ?? "";
      string username = UsernameEntry.Text?.Trim() ?? "";
      string password = PasswordEntry.Text ?? "";
      string confirmPassword = ConfirmPasswordEntry.Text ?? "";
      if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) ||
          string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password)) {
        await DisplayAlert("Missing Information", "Please fill out all required fields.", "OK");
        return;
      }
      if (password != confirmPassword) {
        await DisplayAlert("Password Mismatch", "The passwords you entered do not match.", "OK");
        return;
      }

      // BEFORE (outside the try block):
      // foreach (var account in accountStore.LoadAccounts()) {
      //   if (account.GetAccountUserName() == username) {
      //     await DisplayAlert("Username Already in Use", "Please create a new username.", "OK");
      //     return;
      //   }
      // }
      // WHY: A corrupt sibling file escaped the async handler, and case-only duplicates
      // missed this comparison even though storage normalizes the account filename.
      // AFTER: Check the same normalized filename inside the error boundary. Existing
      // corrupt target files still reserve the name and are never overwritten.
      if (accountStore.AccountExists(username)) {
        await ShowDuplicateUsernameAsync();
        return;
      }

      Account account = new(username, password, firstName, lastName);
      accountStore.CreateAccount(account);
      await DisplayAlert("Account Created", "Your account has been created successfully!", "OK");
      // BEFORE: await Shell.Current.GoToAsync("..");
      // AFTER: Only pop this page; a completed dialog must not pop an unrelated current page.
      if (Shell.Current.CurrentPage == this) {
        await Shell.Current.GoToAsync("..");
      }
    } catch (AccountAlreadyExistsException) {
      // NEW: Another process can create the normalized name after preflight. Preserve its
      // account and present the same duplicate-name message as the initial existence check.
      await ShowDuplicateUsernameAsync();
    } catch (InvalidDataException) {
      await ShowRegistrationErrorAsync("Account Data Error",
          "Saved account information is invalid. No account was overwritten.");
    } catch (ArgumentException ex) {
      await ShowRegistrationErrorAsync("Registration Error", ex.Message);
    } catch (IOException) {
      await ShowRegistrationErrorAsync("Storage Error",
          "The account could not be saved. Please try again.");
    } catch (UnauthorizedAccessException) {
      await ShowRegistrationErrorAsync("Storage Error",
          "The application does not have permission to save the account.");
    } catch (Exception ex) {
      System.Diagnostics.Debug.WriteLine($"Registration failed: {ex.GetType().Name}");
      await ShowRegistrationErrorAsync("Registration Error",
          "Unable to finish registration. Please return to sign in and try again.");
    } finally {
      _isSubmitting = false;
    }
  }

  /// <summary>Uses one consistent message for preflight and concurrent duplicate names.</summary>
  private Task ShowDuplicateUsernameAsync() {
    return ShowRegistrationErrorAsync("Username Already in Use", "Please create a new username.");
  }

  /// <summary>Reports a failure only while this registration page is still visible.</summary>
  private Task ShowRegistrationErrorAsync(string title, string message) {
    return Shell.Current.CurrentPage == this
        ? DisplayAlert(title, message, "OK") : Task.CompletedTask;
  }
}