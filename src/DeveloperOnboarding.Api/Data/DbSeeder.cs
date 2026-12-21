using DeveloperOnboarding.Api.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();

        if (!await db.Roles.AnyAsync())
        {
            await SeedCoreDataAsync(db);
        }

        if (!await db.Projects.AnyAsync(item => item.Name == "Internal Tools"))
        {
            db.Projects.Add(new Project
            {
                Name = "Internal Tools",
                Description = "Sample project that is not assigned to the seeded developer.",
                Instructions = "This project is reserved for assigned-project access checks."
            });
            await db.SaveChangesAsync();
        }
    }

    private static async Task SeedCoreDataAsync(AppDbContext db)
    {

        var adminRole = new Role { RoleName = "Admin" };
        var developerRole = new Role { RoleName = "Developer" };
        db.Roles.AddRange(adminRole, developerRole);
        await db.SaveChangesAsync();

        var hasher = new PasswordHasher<User>();
        var admin = new User
        {
            Email = "admin@company.local",
            RoleId = adminRole.RoleId,
            IsActive = true
        };
        admin.PasswordHash = hasher.HashPassword(admin, "Admin#2026");

        var developerUser = new User
        {
            Email = "dev2041@company.local",
            RoleId = developerRole.RoleId,
            IsActive = true
        };
        developerUser.PasswordHash = hasher.HashPassword(developerUser, "Dev#2026");

        db.Users.AddRange(admin, developerUser);
        await db.SaveChangesAsync();

        var developer = new Developer
        {
            UserId = developerUser.UserId,
            EmployeeCode = "DEV-2041",
            OnboardingStatus = "Pending"
        };
        db.Developers.Add(developer);

        var project = new Project
        {
            Name = "Payments API",
            Description = "Sample onboarding project",
            Instructions = "Use Node.js 20.x, .NET SDK 8.0, and Git."
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        db.DeveloperProjects.Add(new DeveloperProject
        {
            DeveloperId = developer.DeveloperId,
            ProjectId = project.ProjectId
        });
        db.Repositories.Add(new Repository
        {
            ProjectId = project.ProjectId,
            Url = "https://git.company.local/payments-api"
        });
        db.SoftwareRequirements.AddRange(
            new SoftwareRequirement { ProjectId = project.ProjectId, SoftwareName = "Node.js", RequiredVersion = "20.x", VersionRule = "Exact major", ApprovedSource = "nodejs.org LTS" },
            new SoftwareRequirement { ProjectId = project.ProjectId, SoftwareName = ".NET SDK", RequiredVersion = "8.0", VersionRule = "Minimum", ApprovedSource = "Microsoft download" },
            new SoftwareRequirement { ProjectId = project.ProjectId, SoftwareName = "Git", RequiredVersion = "Latest approved", VersionRule = "Minimum", ApprovedSource = "Git for Windows" }
        );
        await db.SaveChangesAsync();
    }
}
