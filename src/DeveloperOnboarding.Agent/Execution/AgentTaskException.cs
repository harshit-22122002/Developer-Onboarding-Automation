namespace DeveloperOnboarding.Agent.Execution;

/// <summary>An expected task failure whose message is safe to show to the developer.</summary>
public class AgentTaskException : Exception
{
    public AgentTaskException(string message) : base(message)
    {
    }
}
