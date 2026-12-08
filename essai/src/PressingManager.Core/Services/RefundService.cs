using PressingManager.Core.Entities;
using PressingManager.Core.Enums;

namespace PressingManager.Core.Services;

public static class RefundService
{
    public static void ValidateRefund(
        decimal refundAmount,
        decimal totalPaid,
        decimal previousRefunds)
    {
        if (refundAmount <= 0)
            throw new ArgumentException(
                "Le montant du remboursement doit être supérieur à zéro.");

        if (totalPaid < 0 || previousRefunds < 0)
            throw new ArgumentException(
                "Les montants fournis sont invalides.");

        decimal remainingRefundable = totalPaid - previousRefunds;

        if (refundAmount > remainingRefundable)
            throw new InvalidOperationException(
                "Le remboursement dépasse le montant encore remboursable.");
    }

    public static void MarkAsCompleted(Refund refund)
    {
        ArgumentNullException.ThrowIfNull(refund);

        if (refund.Status != RefundStatus.Approved)
            throw new InvalidOperationException(
                "Le remboursement doit être approuvé avant sa finalisation.");

        refund.Status = RefundStatus.Completed;
    }
}
