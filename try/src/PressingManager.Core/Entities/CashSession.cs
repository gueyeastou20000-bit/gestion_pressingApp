namespace PressingManager.Core.Entities;

public class CashSession
{
    public int Id { get; set; }
    public int AgencyId { get; set; }
    public int EmployeeId { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public decimal OpeningAmount { get; set; }
    public decimal? ClosingAmount { get; set; }
    public decimal? ExpectedAmount { get; set; }
    public decimal? Difference { get; set; }
    public bool IsClosed { get; set; }
}
