using PressingManager.Core.Enums;

namespace PressingManager.Core.Entities;

public class CashMovement
{
    public int Id { get; set; }
    public int CashSessionId { get; set; }
    public CashMovementType Type { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int EmployeeId { get; set; }
}
