using PressingManager.Core.Enums;

namespace PressingManager.Core.Entities;

public class WorkshopStep
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public WorkshopStatus Status { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int EmployeeId { get; set; }
    public string? Notes { get; set; }
}
