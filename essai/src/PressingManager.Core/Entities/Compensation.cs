namespace PressingManager.Core.Entities;

public class Compensation
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int EmployeeId { get; set; }
}
