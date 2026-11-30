using PressingManager.Core.Enums;

namespace PressingManager.Core.Entities;

public class Payment
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public DateTime PaidAt { get; set; }
    public int EmployeeId { get; set; }
    public string? Reference { get; set; }
}
