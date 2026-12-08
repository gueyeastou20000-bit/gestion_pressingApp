using PressingManager.Core.Enums;

namespace PressingManager.Core.Services;

public static class ReceiptService
{
    public static string GenerateReceiptNumber(ReceiptType type)
    {
        string prefix = type switch
        {
            ReceiptType.Deposit => "DEP",
            ReceiptType.Payment => "PAY",
            ReceiptType.Invoice => "FAC",
            ReceiptType.Refund => "REM",
            ReceiptType.Compensation => "COMP",
            _ => "REC"
        };

        return $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }
}
