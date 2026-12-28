using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Data;

/// <summary>
/// Creates the roles and the first admin. Demo accounts and projects are only added in Development
/// when Seed:DemoData is true.
/// </summary>
public static class DbSeeder
{
    private const string DemoDeveloperEmail = "dev2041@company.local";
    private const string DemoAdminEmail = "admin@company.local";

    public static async Task SeedAsync(AppDbContext db, IConfiguration configuration, IHostEnvironment environment)
    {
        await db.Database.MigrateAsync();

        var seedDemoData = environment.IsDevelopment() && configuration.GetValue<bool>("Seed:DemoData");
        var adminEmail = configuration["Seed:AdminEmail"]?.Trim().ToLowerInvariant();
        var adminPassword = configuration["Seed:AdminPassword"];
        if (!environment.IsDevelopment() && adminEmail == DemoAdminEmail)
        {
            throw new InvalidOperationException("The demo admin account can only be seeded in Development. Set Seed:AdminEmail to a different address.");
        }

        var adminRole = await EnsureRoleAsync(db, RoleNames.Admin);
        var developerRole = await EnsureRoleAsync(db, RoleNames.Developer);

        if (!string.IsNullOrWhiteSpace(adminEmail)
            && !string.IsNullOrWhiteSpace(adminPassword)
            && !await db.Users.AnyAsync(item => item.RoleId == adminRole.RoleId))
        {
            if (!PasswordPolicy.IsStrong(adminPassword))
            {
                throw new InvalidOperationException($"Seed:AdminPassword is too weak. {PasswordPolicy.Requirement}");
            }

            db.Users.Add(CreateUser(adminEmail, adminPassword, adminRole));
            await db.SaveChangesAsync();
        }

        if (seedDemoData && !await db.Projects.AnyAsync()
            && !await db.Users.AnyAsync(item => item.Email == DemoDeveloperEmail))
        {
            await SeedDemoDataAsync(db, developerRole);
        }

        await AssignMissingFoldersAsync(db);
    }

    /// <summary>Projects created before folder names were stored keep the folder they already used.</summary>
    private static async Task AssignMissingFoldersAsync(AppDbContext db)
    {
        var projects = await db.Projects.OrderBy(item => item.ProjectId).ToListAsync();
        var taken = projects.Where(item => item.FolderName.Length > 0).Select(item => item.FolderName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = projects.Where(item => item.FolderName.Length == 0).ToList();
        foreach (var project in missing)
        {
            var folder = InputRules.ToFolderName(project.Name);
            if (taken.Contains(folder))
            {
                folder = InputRules.WithFolderSuffix(folder, project.ProjectId.ToString());
            }

            project.FolderName = folder;
            taken.Add(folder);
        }

        if (missing.Count > 0)
        {
            await db.SaveChangesAsync();
        }
    }

    private static async Task<Role> EnsureRoleAsync(AppDbContext db, string name)
    {
        var role = await db.Roles.FirstOrDefaultAsync(item => item.RoleName == name);
        if (role is null)
        {
            role = new Role { RoleName = name };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
        }

        return role;
    }

    private static User CreateUser(string email, string password, Role role)
    {
        var user = new User { Email = email, RoleId = role.RoleId, IsActive = true };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, password);
        return user;
    }

    private static async Task SeedDemoDataAsync(AppDbContext db, Role developerRole)
    {
        var developer = new Developer
        {
            User = CreateUser(DemoDeveloperEmail, "Dev#2026", developerRole),
            FullName = "Demo Developer",
            EmployeeCode = "DEV-2041",
            JobTitle = "Software Engineer",
            Department = "Engineering",
            Team = "Payments",
            EmploymentType = "Full-time",
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow)
        };

        var payments = new Project
        {
            Name = "Payments API",
            Description = "Sample onboarding project",
            Instructions = "Use Node.js 20.x, .NET SDK 8.0, and Git. Clone the repository and restore dependencies.",
            SoftwareRequirements =
            {
                Requirement(SoftwareCatalog.NodeJs, "20.x", VersionRules.Exact),
                Requirement(SoftwareCatalog.DotNetSdk, "8.0", VersionRules.Minimum),
                Requirement(SoftwareCatalog.Git, "Latest approved", VersionRules.Latest),
                Requirement(SoftwareCatalog.VsCode, "Latest approved", VersionRules.Latest)
            },
            Repositories =
            {
                new Repository
                {
                    Name = "sample-api",
                    Url = "https://github.com/octocat/Hello-World.git",
                    Branch = "master",
                    DependencyType = DependencyTypes.None
                }
            }
        };

        db.Developers.Add(developer);
        db.Projects.Add(payments);
        db.Projects.Add(new Project
        {
            Name = "Internal Tools",
            Description = "Sample project that is not assigned to the demo developer.",
            Instructions = "Used to check assigned-project access."
        });
        db.DeveloperProjects.Add(new DeveloperProject { Developer = developer, Project = payments });
        await db.SaveChangesAsync();
    }

    private static SoftwareRequirement Requirement(string key, string version, string rule)
    {
        var software = SoftwareCatalog.FindSoftware(key)!;
        return new SoftwareRequirement
        {
            SoftwareKey = software.Key,
            SoftwareName = software.Name,
            RequiredVersion = version,
            VersionRule = rule,
            ApprovedSource = software.ApprovedSource
        };
    }
}
