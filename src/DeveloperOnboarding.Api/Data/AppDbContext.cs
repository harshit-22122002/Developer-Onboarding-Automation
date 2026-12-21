using DeveloperOnboarding.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Developer> Developers => Set<Developer>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<DeveloperProject> DeveloperProjects => Set<DeveloperProject>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<SoftwareRequirement> SoftwareRequirements => Set<SoftwareRequirement>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AgentConnection> AgentConnections => Set<AgentConnection>();
    public DbSet<EnvironmentScan> EnvironmentScans => Set<EnvironmentScan>();
    public DbSet<InstalledSoftware> InstalledSoftware => Set<InstalledSoftware>();
    public DbSet<AIPlan> AIPlans => Set<AIPlan>();
    public DbSet<OnboardingTask> OnboardingTasks => Set<OnboardingTask>();
    public DbSet<TaskApproval> TaskApprovals => Set<TaskApproval>();
    public DbSet<TaskExecutionLog> TaskExecutionLogs => Set<TaskExecutionLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Role>().HasKey(role => role.RoleId);
        modelBuilder.Entity<User>().HasKey(user => user.UserId);
        modelBuilder.Entity<Developer>().HasKey(developer => developer.DeveloperId);
        modelBuilder.Entity<Project>().HasKey(project => project.ProjectId);
        modelBuilder.Entity<DeveloperProject>().HasKey(item => new { item.DeveloperId, item.ProjectId });
        modelBuilder.Entity<Repository>().HasKey(repository => repository.RepositoryId);
        modelBuilder.Entity<SoftwareRequirement>().HasKey(requirement => requirement.RequirementId);
        modelBuilder.Entity<Device>().HasKey(device => device.DeviceId);
        modelBuilder.Entity<AgentConnection>().HasKey(connection => connection.ConnectionId);
        modelBuilder.Entity<EnvironmentScan>().HasKey(scan => scan.ScanId);
        modelBuilder.Entity<InstalledSoftware>().HasKey(item => item.InstalledSoftwareId);
        modelBuilder.Entity<AIPlan>().HasKey(plan => plan.PlanId);
        modelBuilder.Entity<OnboardingTask>().HasKey(task => task.TaskId);
        modelBuilder.Entity<TaskApproval>().HasKey(approval => approval.ApprovalId);
        modelBuilder.Entity<TaskExecutionLog>().HasKey(log => log.LogId);

        modelBuilder.Entity<User>()
            .HasIndex(user => user.Email)
            .IsUnique();

        modelBuilder.Entity<User>()
            .HasOne(user => user.Role)
            .WithMany(role => role.Users)
            .HasForeignKey(user => user.RoleId);

        modelBuilder.Entity<Developer>()
            .HasOne(developer => developer.User)
            .WithOne(user => user.Developer)
            .HasForeignKey<Developer>(developer => developer.UserId);

        modelBuilder.Entity<DeveloperProject>()
            .HasOne(item => item.Developer)
            .WithMany(developer => developer.DeveloperProjects)
            .HasForeignKey(item => item.DeveloperId);

        modelBuilder.Entity<DeveloperProject>()
            .HasOne(item => item.Project)
            .WithMany(project => project.DeveloperProjects)
            .HasForeignKey(item => item.ProjectId);

        modelBuilder.Entity<OnboardingTask>()
            .HasOne(task => task.Approval)
            .WithOne(approval => approval.Task)
            .HasForeignKey<TaskApproval>(approval => approval.TaskId);

        modelBuilder.Entity<AIPlan>()
            .HasOne(plan => plan.Developer)
            .WithMany(developer => developer.AIPlans)
            .HasForeignKey(plan => plan.DeveloperId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<AIPlan>()
            .HasOne(plan => plan.Scan)
            .WithMany(scan => scan.AIPlans)
            .HasForeignKey(plan => plan.ScanId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TaskApproval>()
            .HasOne(approval => approval.Developer)
            .WithMany()
            .HasForeignKey(approval => approval.DeveloperId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<TaskExecutionLog>()
            .HasOne(log => log.Device)
            .WithMany(device => device.TaskExecutionLogs)
            .HasForeignKey(log => log.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
