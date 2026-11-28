namespace PressingManager.Core.Entities;

public class Employee
{
    public int Id { get; set; }

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string PhoneNumber { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public int CompanyId { get; set; }

    public Company? Company { get; set; }

    public int AgencyId { get; set; }

    public Agency? Agency { get; set; }

    public int RoleId { get; set; }

    public Role? EmployeeRole { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}