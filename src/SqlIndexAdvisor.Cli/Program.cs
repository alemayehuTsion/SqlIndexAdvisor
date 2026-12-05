using Microsoft.Data.SqlClient;

using SqlIndexAdvisor.Cli;

try
{
    return (int)await AdvisorRun.ExecuteAsync(args, Console.In, Console.Out);
}
catch (CliException exception)
{
    Console.Error.WriteLine(exception.Message);
    if (exception.ExitCode == ExitCode.Usage)
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine(CliArguments.Usage);
    }

    return (int)exception.ExitCode;
}
catch (SqlException exception)
{
    Console.Error.WriteLine($"SQL Server error {exception.Number}: {exception.Message}");
    return (int)ExitCode.Database;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Unexpected error, please report it: {exception}");
    return (int)ExitCode.Unexpected;
}
