namespace SqlIndexAdvisor.Cli;

// A failure the user can act on: shown as one message without a stack trace.
internal sealed class CliException(string message, ExitCode exitCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public ExitCode ExitCode { get; } = exitCode;
}
