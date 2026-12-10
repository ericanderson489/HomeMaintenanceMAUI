namespace HomeMaintenanceMAUI.Models.Records;

/// <summary>
/// Stores one renovation checklist step independently of maintenance task status.
/// </summary>
internal sealed record RenovationChecklistItem(Guid Id, string Title, bool IsComplete = false);
