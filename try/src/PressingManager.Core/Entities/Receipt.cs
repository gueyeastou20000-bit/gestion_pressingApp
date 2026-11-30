using PressingManager.Core.Enums;

namespace PressingManager.Core.Entities;

public class Receipt
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Number { get; set; } = string.Empty;
    public ReceiptType Type { get; set; }
    public decimal Amount { get; set; }
    public DateTime IssuedAt { get; set; }
    public int EmployeeId { get; set; }
}
