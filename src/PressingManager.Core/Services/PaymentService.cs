using PressingManager.Core.Entities;

namespace PressingManager.Core.Services;

public static class PaymentService
{
    public static decimal GetTotalPaid(IEnumerable<Payment> payments)
    {
        ArgumentNullException.ThrowIfNull(payments);

        return payments.Sum(payment => payment.Amount);
    }

    public static decimal GetRemainingBalance(
        decimal orderTotal,
        IEnumerable<Payment> payments)
    {
        if (orderTotal < 0)
            throw new ArgumentOutOfRangeException(nameof(orderTotal));

        decimal totalPaid = GetTotalPaid(payments);

        return Math.Max(0, orderTotal - totalPaid);
    }

    public static void ValidatePayment(decimal amount)
    {
        if (amount <= 0)
        {
            throw new ArgumentException(
                "Le montant du paiement doit être supérieur à zéro.",
                nameof(amount));
        }
    }

    public static bool IsFullyPaid(
        decimal orderTotal,
        IEnumerable<Payment> payments)
    {
        return GetRemainingBalance(orderTotal, payments) == 0;
    }
}
