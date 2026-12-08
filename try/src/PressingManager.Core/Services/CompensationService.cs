using PressingManager.Core.Entities;

namespace PressingManager.Core.Services;

public static class CompensationService
{
    public static void ValidateCompensation(decimal amount)
    {
        if (amount <= 0)
            throw new ArgumentException(
                "Le montant de la compensation doit être supérieur à zéro.");
    }

    public static Compensation CreateCompensation(
        int orderId,
        decimal amount,
        string reason,
        int employeeId)
    {
        ValidateCompensation(amount);

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException(
                "Le motif de la compensation est obligatoire.");

        return new Compensation
        {
            OrderId = orderId,
            Amount = amount,
            Reason = reason.Trim(),
            CreatedAt = DateTime.Now,
            EmployeeId = employeeId
        };
    }
}
