namespace SqlIndexAdvisor.Core.Scripts;

public sealed record ScriptOptions
{
    // ONLINE index operations need Enterprise or Developer edition; the default script runs on every edition.
    public bool Online { get; init; }
}
