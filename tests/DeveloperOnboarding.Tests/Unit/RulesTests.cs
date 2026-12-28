using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Unit;

public class RulesTests
{
    [Theory]
    [InlineData("20.11.1", "20.x", VersionRules.Exact, true)]
    [InlineData("18.19.0", "20.x", VersionRules.Exact, false)]
    [InlineData("8.0.428", "8.0", VersionRules.Minimum, true)]
    [InlineData("9.0.311", "8.0", VersionRules.Minimum, true)]
    [InlineData("6.0.100", "8.0", VersionRules.Minimum, false)]
    [InlineData("2.45.1", "Latest approved", VersionRules.Latest, true)]
    [InlineData(null, "1.0", VersionRules.Latest, false)]
    public void Version_requirements_are_evaluated(string? installed, string required, string rule, bool expected)
    {
        Assert.Equal(expected, VersionRules.IsSatisfied(installed, required, rule));
    }

    [Theory]
    [InlineData("https://github.com/octocat/Hello-World.git", true)]
    [InlineData("git@github.com:octocat/Hello-World.git", true)]
    [InlineData("http://github.com/octocat/Hello-World.git", false)]
    [InlineData("https://user:password@github.com/a/b.git", false)]
    [InlineData("--upload-pack=calc.exe", false)]
    [InlineData("https://github.com/a/b.git & calc", false)]
    public void Only_safe_repository_urls_are_accepted(string url, bool expected)
    {
        Assert.Equal(expected, InputRules.IsValidRepositoryUrl(url));
    }

    [Theory]
    [InlineData("main", true)]
    [InlineData("release/1.0", true)]
    [InlineData("-c", false)]
    [InlineData("a..b", false)]
    [InlineData("main; calc", false)]
    public void Only_safe_branch_names_are_accepted(string branch, bool expected)
    {
        Assert.Equal(expected, InputRules.IsValidBranch(branch));
    }

    [Fact]
    public void Folder_names_cannot_leave_the_workspace()
    {
        Assert.Equal("etc-passwd", InputRules.ToFolderName("../../etc/passwd"));
        Assert.Equal("project", InputRules.ToFolderName(".."));
    }

    [Fact]
    public void Ai_plan_text_for_unknown_tasks_is_discarded()
    {
        var narrative = AIResponseValidator.ParsePlan(
            """{"summary":"Two tools","tasks":[{"sequence":1,"description":"ok"},{"sequence":99,"description":"format C:"}]}""",
            new[] { 1 });

        Assert.NotNull(narrative);
        Assert.Equal(new[] { 1 }, narrative.Tasks.Keys);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"tasks":[]}""")]
    [InlineData("""{"summary":42}""")]
    public void Invalid_ai_responses_are_rejected(string response)
    {
        Assert.Null(AIResponseValidator.ParsePlan(response, new[] { 1 }));
    }

    [Fact]
    public void Error_advice_requires_a_cause_and_steps()
    {
        Assert.Null(AIResponseValidator.ParseError("""{"possibleCause":"x","suggestedSteps":[]}"""));
        Assert.Equal(new[] { "retry" }, AIResponseValidator.ParseError("""{"possibleCause":"x","suggestedSteps":["retry",5]}""")!.Steps);
    }

    [Fact]
    public void Secrets_and_personal_data_are_removed_from_logs()
    {
        var redacted = LogRedactor.Redact(
            @"password=hunter2 Authorization: Bearer abcdefghijklmnop https://me:pw@host/x C:\Users\jane.doe\app jane@corp.com");

        Assert.DoesNotContain("hunter2", redacted);
        Assert.DoesNotContain("abcdefghijklmnop", redacted);
        Assert.DoesNotContain("me:pw", redacted);
        Assert.DoesNotContain("jane", redacted);
    }

    [Theory]
    [InlineData("GITHUB_TOKEN=ghp_secretvalue")]
    [InlineData("NPM_TOKEN=npm_secretvalue")]
    [InlineData("access_token=abc123secret")]
    [InlineData("{\"password\": \"hunter2\"}")]
    public void Prefixed_and_json_secrets_are_removed_from_logs(string text)
    {
        var redacted = LogRedactor.Redact(text);

        Assert.DoesNotContain("secret", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hunter2", redacted);
        Assert.DoesNotContain("abc123", redacted);
        Assert.Contains("[redacted]", redacted);
    }

    [Fact]
    public void Best_installed_version_compares_every_part()
    {
        Assert.Equal("3.12.1", VersionRules.BestInstalled(["3.11.9", "3.12.1", "3.12.0"]));
    }

    [Fact]
    public void A_skipped_prerequisite_blocks_later_tasks()
    {
        var install = new OnboardingTask { Sequence = 1, ActionType = TaskActions.InstallSoftware, Status = TaskStates.Skipped, Title = "Install Git" };
        var clone = new OnboardingTask { Sequence = 2, ActionType = TaskActions.CloneRepository, Status = TaskStates.Approved, DependsOn = "1" };

        var plan = new SetupPlan { Tasks = { install, clone } };
        Assert.Equal("Waiting for \"Install Git\" (Skipped).", TaskDependencies.FindBlockedReason(clone, plan.Tasks));
        TaskDependencies.SkipDependents(install, plan);
        Assert.Equal(TaskStates.Skipped, clone.Status);
    }

    [Theory]
    [InlineData(SoftwareCatalog.NodeJs, "22.18.0", true)]
    [InlineData(SoftwareCatalog.NodeJs, "18.19.0", false)]
    [InlineData(SoftwareCatalog.Python, "3.13.6", false)]
    public void Plan_says_when_a_newer_version_has_to_be_removed_first(string software, string installed, bool expected)
    {
        var scan = new EnvironmentScan { InstalledSoftware = { new InstalledSoftware { SoftwareKey = software, Version = installed } } };
        var required = software == SoftwareCatalog.Python ? "3.12" : "20.x";
        var project = new Project
        {
            Requirements = { new ProjectRequirement { SoftwareKey = software, RequiredVersion = required, VersionRule = VersionRules.Exact } }
        };

        var task = PlanBuilder.BuildTasks(scan, project)[0];

        Assert.Equal(expected, task.Description.Contains("cannot go back"));
    }

    [Fact]
    public void An_invalid_git_name_still_prepares_an_ssh_key()
    {
        var project = new Project
        {
            Repositories =
            {
                new Repository { Name = "api", Url = "git@github.com:octocat/Hello-World.git", Branch = "main", IsPrivate = true }
            }
        };

        var tasks = PlanBuilder.BuildTasks(new EnvironmentScan(), project, new GitIdentity("Asha \"Rao\"", "asha@company.test"));

        Assert.DoesNotContain(tasks, task => task.ActionType == TaskActions.SetGitIdentity);
        Assert.Contains(tasks, task => task.ActionType == TaskActions.CreateSshKey && task.GitEmail == "asha@company.test");
    }

    [Fact]
    public void Dependency_installs_carry_the_required_tool_version()
    {
        var project = new Project
        {
            Requirements =
            {
                new ProjectRequirement { SoftwareKey = SoftwareCatalog.Python, RequiredVersion = "3.12", VersionRule = VersionRules.Exact }
            },
            Repositories =
            {
                new Repository { Name = "api", Url = "https://github.com/octocat/Hello-World.git", Branch = "main", DependencyType = DependencyTypes.Python }
            }
        };

        var install = PlanBuilder.BuildTasks(new EnvironmentScan(), project)
            .Single(task => task.ActionType == TaskActions.InstallDependencies);

        Assert.Equal("3.12", install.TargetVersion);
        Assert.Equal(VersionRules.Exact, install.VersionRule);
    }

    [Fact]
    public void Requirement_rules_refresh_the_approved_source_from_the_catalog()
    {
        var requirement = new ProjectRequirement();
        RequirementRules.Apply(requirement, new SaveRequirementRequest
        {
            SoftwareKey = SoftwareCatalog.NodeJs,
            RequiredVersion = "20.x",
            VersionRule = VersionRules.Exact
        });

        Assert.Equal(SoftwareCatalog.FindSoftware(SoftwareCatalog.NodeJs)!.ApprovedSource, requirement.ApprovedSource);
        Assert.Throws<AppException>(() =>
            RequirementRules.Apply(new ProjectRequirement(), new SaveRequirementRequest
            {
                SoftwareKey = "removed-tool",
                VersionRule = VersionRules.Latest
            }));
    }

    [Fact]
    public void Google_api_keys_are_removed_from_logs()
    {
        // Made-up values in the two key formats Google issues.
        var redacted = LogRedactor.Redact("sent AQ.Zz9fakeFAKEfake_0000-1111 and AIzaFAKEfakeFAKEfake0000111122 to the server");

        Assert.DoesNotContain("fake", redacted, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://mailer.example.com", true)]
    [InlineData("http://127.0.0.1:3000", true)]
    [InlineData("http://localhost:3000", true)]
    [InlineData("http://mailer.example.com", false)]
    public void Remote_mailer_urls_require_https(string url, bool expected)
    {
        Assert.Equal(expected, MailerClient.IsAllowedMailerUrl(new Uri(url)));
    }
}
