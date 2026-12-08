using PressingManager.Core.Entities;
using PressingManager.Core.Enums;

namespace PressingManager.Core.Services;

public static class CashRegisterService
{
    public static decimal CalculateExpectedAmount(
        CashSession session,
        IEnumerable<CashMovement> movements)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(movements);

        decimal income = movements
            .Where(m => m.Type == CashMovementType.Income)
            .Sum(m => m.Amount);

        decimal expenses = movements
            .Where(m => m.Type == CashMovementType.Expense)
            .Sum(m => m.Amount);

        return session.OpeningAmount + income - expenses;
    }

    public static decimal CalculateDifference(
        decimal expectedAmount,
        decimal actualAmount)
    {
        return actualAmount - expectedAmount;
    }

    public static void ValidateOpeningAmount(decimal amount)
    {
        if (amount < 0)
            throw new ArgumentException(
                "Le montant d'ouverture ne peut pas être négatif.");
    }

    public static void ValidateMovement(decimal amount)
    {
        if (amount <= 0)
            throw new ArgumentException(
                "Le montant du mouvement doit être supérieur à zéro.");
    }

    public static void CloseSession(
        CashSession session,
        IEnumerable<CashMovement> movements,
        decimal actualAmount)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session.IsClosed)
            throw new InvalidOperationException(
                "Cette session de caisse est déjà clôturée.");

        if (actualAmount < 0)
            throw new ArgumentException(
                "Le montant compté ne peut pas être négatif.");

        decimal expected = CalculateExpectedAmount(session, movements);

        session.ExpectedAmount = expected;
        session.ClosingAmount = actualAmount;
        session.Difference = CalculateDifference(expected, actualAmount);
        session.ClosedAt = DateTime.Now;
        session.IsClosed = true;
    }
}
