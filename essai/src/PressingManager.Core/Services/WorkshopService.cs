using PressingManager.Core.Entities;
using PressingManager.Core.Enums;

namespace PressingManager.Core.Services;

public static class WorkshopService
{
    public static WorkshopStatus GetNextStatus(WorkshopStatus current)
    {
        return current switch
        {
            WorkshopStatus.Received => WorkshopStatus.WaitingForWashing,
            WorkshopStatus.WaitingForWashing => WorkshopStatus.Washing,
            WorkshopStatus.Washing => WorkshopStatus.Drying,
            WorkshopStatus.Drying => WorkshopStatus.Ironing,
            WorkshopStatus.Ironing => WorkshopStatus.Packaging,
            WorkshopStatus.Packaging => WorkshopStatus.Ready,
            WorkshopStatus.Ready => throw new InvalidOperationException(
                "La commande est déjà prête."),
            _ => throw new ArgumentOutOfRangeException(nameof(current))
        };
    }

    public static bool CanAdvance(WorkshopStatus current)
    {
        return current != WorkshopStatus.Ready;
    }

    public static WorkshopStatus CompleteStep(WorkshopStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        if (step.CompletedAt.HasValue)
        {
            throw new InvalidOperationException(
                "Cette étape est déjà terminée.");
        }

        step.CompletedAt = DateTime.Now;

        if (step.Status == WorkshopStatus.Ready)
        {
            return WorkshopStatus.Ready;
        }

        return GetNextStatus(step.Status);
    }
}
