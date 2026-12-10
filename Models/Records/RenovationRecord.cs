using HomeMaintenanceMAUI.Models;

namespace HomeMaintenanceMAUI.Models.Records;

// Represents a renovation project stored in an account file.
internal sealed record RenovationRecord(
    Guid Id,
    string Name,
    string Description,
    DateTime StartDate,
    DateTime? TargetCompletionDate = null,
    RenovationStatus Status = RenovationStatus.Planned,
    decimal EstimatedCost = 0m,
    decimal ActualCost = 0m,
    DateTime? CompletedAt = null,
    // BEFORE: bool IsArchived = false
    // WHY: Projects had no saved task links or checklist items.
    // AFTER: Optional collections preserve compatibility with existing account files.
    bool IsArchived = false,
    List<Guid>? LinkedTaskIds = null,
    List<RenovationChecklistItem>? Checklist = null
);
