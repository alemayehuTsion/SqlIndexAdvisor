using System.Text.Json;

using SqlIndexAdvisor.Core.Measurement;

namespace SqlIndexAdvisor.Cli;

internal sealed class MeasurementStore(string directory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string PathOf(string label) => Path.GetFullPath(Path.Combine(directory, $"{label}.json"));

    public bool Exists(string label) => File.Exists(PathOf(label));

    public void Save(WorkloadMeasurement measurement)
    {
        Directory.CreateDirectory(Path.GetFullPath(directory));
        File.WriteAllText(PathOf(measurement.Label), JsonSerializer.Serialize(measurement, JsonOptions));
    }

    public WorkloadMeasurement Load(string label)
    {
        var path = PathOf(label);
        if (!File.Exists(path))
        {
            throw new CliException($"There is no saved measurement '{label}' ({path}). Measure it first with --measure {label}.", ExitCode.Measurement);
        }

        try
        {
            return JsonSerializer.Deserialize<WorkloadMeasurement>(File.ReadAllText(path), JsonOptions)
                ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException exception)
        {
            throw new CliException($"The saved measurement {path} cannot be read: {exception.Message}", ExitCode.Measurement, exception);
        }
    }
}
