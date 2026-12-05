namespace SqlIndexAdvisor.Cli;

internal enum ExitCode
{
    Success = 0,
    Cancelled = 1,
    Usage = 2,
    Configuration = 3,
    Database = 4,
    Validation = 5,
    AuditLog = 6,
    Scripts = 7,
    Measurement = 8,

    // EX_SOFTWARE from sysexits.h: a bug, not a problem the user can fix.
    Unexpected = 70,
}
