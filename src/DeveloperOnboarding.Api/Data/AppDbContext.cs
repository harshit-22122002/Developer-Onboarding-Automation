using DeveloperOnboarding.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DeveloperOnboarding.Api.Data;

public class AppDbContext : DbContext
{
    private readonly IAuditActor _actor;

    public AppDbContext(DbContextOptions<AppDbContext> options, IAuditActor? actor = null) : base(options)
    {
        _actor = actor ?? new SystemAuditActor();
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var audit = AuditTrail.Capture(ChangeTracker, _actor);
        if (audit.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        // The audit entries and the changes they describe are committed together.
        await using var transaction = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        AuditTrail.Complete(audit);
        AuditEntries.AddRange(audit.Select(item => item.Audit));
        await base.SaveChangesAsync(true, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return saved;
    }

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Offboarding> Offboardings => Set<Offboarding>();
    public DbSet<DeviceCleanup> DeviceCleanups => Set<DeviceCleanup>();

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Developer> Developers => Set<Developer>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<DeveloperProject> DeveloperProjects => Set<DeveloperProject>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<ProjectRequirement> Requirements => Set<ProjectRequirement>();
    public DbSet<SetupTemplate> SetupTemplates => Set<SetupTemplate>();
    public DbSet<TemplateRequirement> TemplateRequirements => Set<TemplateRequirement>();
    public DbSet<EnvironmentVariable> EnvironmentVariables => Set<EnvironmentVariable>();
    public DbSet<PairingCode> PairingCodes => Set<PairingCode>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AgentConnection> AgentConnections => Set<AgentConnection>();
    public DbSet<EnvironmentScan> EnvironmentScans => Set<EnvironmentScan>();
    public DbSet<InstalledSoftware> InstalledSoftware => Set<InstalledSoftware>();
    public DbSet<SetupPlan> SetupPlans => Set<SetupPlan>();
    public DbSet<OnboardingTask> OnboardingTasks => Set<OnboardingTask>();
    public DbSet<TaskApproval> TaskApprovals => Set<TaskApproval>();
    public DbSet<TaskExecutionLog> TaskExecutionLogs => Set<TaskExecutionLog>();
    public DbSet<EmailNotification> EmailNotifications => Set<EmailNotification>();
    public DbSet<AccountToken> AccountTokens => Set<AccountToken>();
    public DbSet<RevokedSession> RevokedSessions => Set<RevokedSession>();

    /// <summary>SQL Server drops the DateTime kind; every stored timestamp is UTC.</summary>
    private sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
    {
        public UtcDateTimeConverter()
            : base(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
        {
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Role>(entity =>
        {
            entity.HasKey(item => item.RoleId);
            entity.Property(item => item.RoleName).HasMaxLength(30);
            entity.HasIndex(item => item.RoleName).IsUnique();
        });

        model.Entity<User>(entity =>
        {
            entity.HasKey(item => item.UserId);
            entity.Property(item => item.Email).HasMaxLength(256);
            entity.HasIndex(item => item.Email).IsUnique();
            entity.HasOne(item => item.Role).WithMany(role => role.Users).HasForeignKey(item => item.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<Developer>(entity =>
        {
            entity.HasKey(item => item.DeveloperId);
            entity.Property(item => item.FullName).HasMaxLength(150);
            entity.Property(item => item.EmployeeCode).HasMaxLength(30);
            entity.Property(item => item.OnboardingStatus).HasMaxLength(30);
            entity.Property(item => item.PhoneNumber).HasMaxLength(20);
            entity.Property(item => item.JobTitle).HasMaxLength(100);
            entity.Property(item => item.Department).HasMaxLength(100);
            entity.Property(item => item.Team).HasMaxLength(100);
            entity.Property(item => item.Location).HasMaxLength(100);
            entity.Property(item => item.EmploymentType).HasMaxLength(20);
            entity.Property(item => item.ManagerName).HasMaxLength(150);
            entity.Property(item => item.ManagerEmail).HasMaxLength(256);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => item.EmployeeCode).IsUnique();
            entity.HasOne(item => item.User).WithOne(user => user.Developer).HasForeignKey<Developer>(item => item.UserId);
        });

        model.Entity<Project>(entity =>
        {
            entity.HasKey(item => item.ProjectId);
            entity.Property(item => item.Name).HasMaxLength(150);
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.Property(item => item.Instructions).HasMaxLength(4000);
            entity.Property(item => item.FolderName).HasMaxLength(60);
            entity.Property(item => item.Revision).IsConcurrencyToken();
        });

        model.Entity<DeveloperProject>(entity =>
        {
            entity.HasKey(item => new { item.DeveloperId, item.ProjectId });
            entity.HasOne(item => item.Developer).WithMany(developer => developer.DeveloperProjects).HasForeignKey(item => item.DeveloperId);
            entity.HasOne(item => item.Project).WithMany(project => project.DeveloperProjects).HasForeignKey(item => item.ProjectId);
        });

        model.Entity<Repository>(entity =>
        {
            entity.HasKey(item => item.RepositoryId);
            entity.Property(item => item.Name).HasMaxLength(100);
            entity.Property(item => item.Url).HasMaxLength(500);
            entity.Property(item => item.Branch).HasMaxLength(100);
            entity.Property(item => item.DependencyType).HasMaxLength(20);
            entity.Property(item => item.WorkingFolder).HasMaxLength(200);
            entity.Property(item => item.Revision).IsConcurrencyToken();
        });

        model.Entity<ProjectRequirement>(entity =>
        {
            entity.ToTable("SoftwareRequirements");
            entity.HasKey(item => item.RequirementId);
            entity.Property(item => item.Category).HasMaxLength(20);
            entity.Property(item => item.SoftwareKey).HasMaxLength(50);
            entity.Property(item => item.SoftwareName).HasMaxLength(100);
            entity.Property(item => item.RequiredVersion).HasMaxLength(30);
            entity.Property(item => item.VersionRule).HasMaxLength(20);
            entity.Property(item => item.ApprovedSource).HasMaxLength(200);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => new { item.ProjectId, item.SoftwareKey }).IsUnique();
        });

        model.Entity<Offboarding>(entity =>
        {
            entity.HasKey(item => item.OffboardingId);
            entity.Property(item => item.SecretsRotatedBy).HasMaxLength(256);
            entity.HasOne(item => item.Developer).WithMany().HasForeignKey(item => item.DeveloperId);
        });

        model.Entity<DeviceCleanup>(entity =>
        {
            entity.HasKey(item => item.DeviceCleanupId);
            entity.Property(item => item.Status).HasMaxLength(20).IsConcurrencyToken();
            entity.Property(item => item.Note).HasMaxLength(400);
            entity.HasOne(item => item.Offboarding).WithMany(offboarding => offboarding.Cleanups).HasForeignKey(item => item.OffboardingId);
            entity.HasOne(item => item.Device).WithMany().HasForeignKey(item => item.DeviceId).OnDelete(DeleteBehavior.NoAction);
        });

        model.Entity<SetupTemplate>(entity =>
        {
            entity.HasKey(item => item.SetupTemplateId);
            entity.Property(item => item.Name).HasMaxLength(100);
            entity.Property(item => item.Description).HasMaxLength(500);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => item.Name).IsUnique();
        });

        model.Entity<TemplateRequirement>(entity =>
        {
            entity.HasKey(item => item.TemplateRequirementId);
            entity.Property(item => item.Category).HasMaxLength(20);
            entity.Property(item => item.SoftwareKey).HasMaxLength(50);
            entity.Property(item => item.SoftwareName).HasMaxLength(100);
            entity.Property(item => item.RequiredVersion).HasMaxLength(30);
            entity.Property(item => item.VersionRule).HasMaxLength(20);
            entity.Property(item => item.ApprovedSource).HasMaxLength(200);
            entity.HasIndex(item => new { item.SetupTemplateId, item.SoftwareKey }).IsUnique();
            entity.HasOne(item => item.Template).WithMany(template => template.Requirements).HasForeignKey(item => item.SetupTemplateId);
        });

        model.Entity<EnvironmentVariable>(entity =>
        {
            entity.HasKey(item => item.EnvironmentVariableId);
            entity.Property(item => item.Name).HasMaxLength(100);
            entity.Property(item => item.Revision).IsConcurrencyToken();
            entity.HasIndex(item => new { item.ProjectId, item.Name }).IsUnique();
            entity.HasOne(item => item.Project).WithMany(project => project.EnvironmentVariables).HasForeignKey(item => item.ProjectId);
        });

        model.Entity<PairingCode>(entity =>
        {
            entity.HasKey(item => item.PairingCodeId);
            entity.Property(item => item.CodeHash).HasMaxLength(64);
            entity.HasIndex(item => item.CodeHash);
            entity.HasOne(item => item.Developer).WithMany().HasForeignKey(item => item.DeveloperId);
        });

        model.Entity<Device>(entity =>
        {
            entity.HasKey(item => item.DeviceId);
            entity.Property(item => item.MachineName).HasMaxLength(100);
            entity.Property(item => item.OperatingSystem).HasMaxLength(200);
            entity.Property(item => item.SecretHash).HasMaxLength(64);
            entity.HasOne(item => item.Developer).WithMany(developer => developer.Devices).HasForeignKey(item => item.DeveloperId);
        });

        model.Entity<AgentConnection>(entity =>
        {
            entity.HasKey(item => item.ConnectionId);
            entity.Property(item => item.AgentVersion).HasMaxLength(30);
            entity.HasOne(item => item.Device).WithOne(device => device.Connection).HasForeignKey<AgentConnection>(item => item.DeviceId);
        });

        model.Entity<EnvironmentScan>(entity =>
        {
            entity.HasKey(item => item.ScanId);
            entity.Property(item => item.MachineName).HasMaxLength(100);
            entity.Property(item => item.OperatingSystem).HasColumnName("OsInfo").HasMaxLength(300);
            entity.HasOne(item => item.Device).WithMany(device => device.EnvironmentScans).HasForeignKey(item => item.DeviceId);
        });

        model.Entity<InstalledSoftware>(entity =>
        {
            entity.HasKey(item => item.InstalledSoftwareId);
            entity.Property(item => item.SoftwareKey).HasMaxLength(50);
            entity.Property(item => item.Name).HasMaxLength(100);
            entity.Property(item => item.Version).HasMaxLength(50);
            entity.Property(item => item.Status).HasMaxLength(20);
            entity.HasOne(item => item.Scan).WithMany(scan => scan.InstalledSoftware).HasForeignKey(item => item.ScanId);
        });

        model.Entity<SetupPlan>(entity =>
        {
            entity.ToTable("AIPlans");
            entity.HasKey(item => item.PlanId);
            entity.Property(item => item.Source).HasMaxLength(60);
            entity.Property(item => item.Status).HasMaxLength(20);
            entity.Property(item => item.OutdatedReason).HasMaxLength(300);
            entity.HasOne(item => item.Project).WithMany(project => project.SetupPlans).HasForeignKey(item => item.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Developer).WithMany(developer => developer.SetupPlans).HasForeignKey(item => item.DeveloperId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Scan).WithMany().HasForeignKey(item => item.ScanId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<OnboardingTask>(entity =>
        {
            entity.HasKey(item => item.TaskId);
            entity.Property(item => item.ActionType).HasMaxLength(40);
            entity.Property(item => item.Title).HasMaxLength(200);
            // Stops an approval, rejection or new plan from overwriting a task the agent has just claimed.
            entity.Property(item => item.Status).HasMaxLength(30).IsConcurrencyToken();
            entity.Property(item => item.ParametersHash).HasMaxLength(64);
            entity.Property(item => item.EnvironmentVariablesHash).HasMaxLength(64);
            entity.Property(item => item.DispatchedVariableNames).HasMaxLength(4000);
            entity.Property(item => item.WorkingFolder).HasMaxLength(200);
            entity.Property(item => item.RepositoryFolder).HasMaxLength(60);
            entity.Property(item => item.GitName).HasMaxLength(150);
            entity.Property(item => item.GitEmail).HasMaxLength(256);
            entity.Property(item => item.StatusNote).HasMaxLength(400);
            entity.HasIndex(item => item.Status);
            entity.HasOne(item => item.Plan).WithMany(plan => plan.Tasks).HasForeignKey(item => item.PlanId);
        });

        model.Entity<TaskApproval>(entity =>
        {
            entity.HasKey(item => item.ApprovalId);
            entity.Property(item => item.Decision).HasMaxLength(20);
            entity.Property(item => item.Comment).HasMaxLength(500);
            entity.HasOne(item => item.Task).WithMany(task => task.Approvals).HasForeignKey(item => item.TaskId);
            entity.HasOne(item => item.Developer).WithMany().HasForeignKey(item => item.DeveloperId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<TaskExecutionLog>(entity =>
        {
            entity.HasKey(item => item.LogId);
            entity.Property(item => item.Result).HasMaxLength(20);
            entity.HasOne(item => item.Task).WithMany(task => task.ExecutionLogs).HasForeignKey(item => item.TaskId);
            entity.HasOne(item => item.Device).WithMany().HasForeignKey(item => item.DeviceId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<EmailNotification>(entity =>
        {
            entity.HasKey(item => item.EmailNotificationId);
            entity.Property(item => item.Kind).HasMaxLength(40);
            entity.Property(item => item.Recipient).HasMaxLength(256);
            entity.Property(item => item.Subject).HasMaxLength(200);
            entity.Property(item => item.Status).HasMaxLength(20);
            entity.Property(item => item.LastError).HasMaxLength(400);
            entity.HasIndex(item => new { item.Status, item.NextAttemptAt });
        });

        model.Entity<AuditEntry>(entity =>
        {
            entity.HasKey(item => item.AuditEntryId);
            entity.Property(item => item.Actor).HasMaxLength(256);
            entity.Property(item => item.Action).HasMaxLength(20);
            entity.Property(item => item.EntityType).HasMaxLength(40);
            entity.Property(item => item.EntityId).HasMaxLength(40);
            entity.Property(item => item.Target).HasMaxLength(256);
            entity.Property(item => item.IpAddress).HasMaxLength(64);
            entity.HasIndex(item => item.OccurredAt);
        });

        model.Entity<AccountToken>(entity =>
        {
            entity.HasKey(item => item.AccountTokenId);
            entity.Property(item => item.Purpose).HasMaxLength(30);
            entity.Property(item => item.TokenHash).HasMaxLength(64);
            entity.Property(item => item.Email).HasMaxLength(256);
            entity.HasIndex(item => item.TokenHash).IsUnique();
            entity.Property(item => item.UsedAt).IsConcurrencyToken();
            entity.HasOne(item => item.User).WithMany().HasForeignKey(item => item.UserId);
        });

        model.Entity<RevokedSession>(entity =>
        {
            entity.HasKey(item => item.SessionId);
            entity.Property(item => item.SessionId).HasMaxLength(64);
            entity.HasIndex(item => item.ExpiresAt);
        });
    }
}
