using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Entities;

/// <summary>Status changes of an onboarding task.</summary>
public partial class OnboardingTask
{
    private const int MaxNoteLength = 400;
    public const string RestartNote = "Restart Windows to finish this installation. Setup continues automatically afterwards.";
    private const string DependencySkipNote = "Skipped because a required task was rejected: ";

    public bool IsWaiting() => Status is TaskStates.AwaitingApproval or TaskStates.Approved;

    public bool InstallsSoftware() => ActionType is TaskActions.InstallSoftware or TaskActions.UpdateSoftware;

    public bool HasEnvConflict() => ActionType == TaskActions.WriteEnvFile && StatusNote == EnvConflict.Note;

    public bool IsSkippedByDependency() => Status == TaskStates.Skipped && HasDependencySkipNote();

    public bool HasDependencySkipNote() => StatusNote?.StartsWith(DependencySkipNote, StringComparison.Ordinal) == true;

    public void Skip(string note)
    {
        Status = TaskStates.Skipped;
        StatusNote = note.Length > MaxNoteLength ? note[..MaxNoteLength] : note;
    }

    public void SkipBecauseRejected(OnboardingTask prerequisite) => Skip($"{DependencySkipNote}{prerequisite.Title}.");

    public void AwaitApproval(string? note = null)
    {
        Status = TaskStates.AwaitingApproval;
        StatusNote = note;
    }

    public void Retry(string? note)
    {
        AwaitApproval(note);
        ClearRunTimes();
        RestartPendingSince = null;
        ResumedAfterRestart = false;
    }

    public bool CanWaitForRestart() => InstallsSoftware() && !ResumedAfterRestart;

    public void WaitForRestart(DateTime since)
    {
        Finish(TaskStates.Failed, RestartNote);
        RestartPendingSince = since;
    }

    public void ResumeAfterRestart()
    {
        RestartPendingSince = null;
        ResumedAfterRestart = true;
        QueueAgain("Continuing after Windows restarted.");
    }

    public void ReviewAfterRestart()
    {
        RestartPendingSince = null;
        ResumedAfterRestart = true;
        AwaitApproval("Windows restarted. Approve this task again to continue.");
        ClearRunTimes();
    }

    public void QueueAgain(string note)
    {
        Status = TaskStates.Approved;
        StatusNote = note;
        ClearRunTimes();
    }

    public void Decide(string decision)
    {
        Status = decision == TaskApproval.Approved ? TaskStates.Approved : TaskStates.Rejected;
        if (!OverwriteLocalValues)
        {
            StatusNote = null;
        }
    }

    public void Finish(string status, string? note = null)
    {
        Status = status;
        CompletedAt = DateTime.UtcNow;
        StatusNote = note;
    }

    public void Fail()
    {
        Status = TaskStates.Failed;
        CompletedAt = DateTime.UtcNow;
    }

    public IEnumerable<int> Dependencies() => string.IsNullOrEmpty(DependsOn)
        ? Enumerable.Empty<int>()
        : DependsOn.Split(',').Select(int.Parse);

    private void ClearRunTimes()
    {
        StartedAt = null;
        CompletedAt = null;
    }
}
