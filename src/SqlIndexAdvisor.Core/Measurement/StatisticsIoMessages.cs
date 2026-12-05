using System.Globalization;
using System.Text.RegularExpressions;

namespace SqlIndexAdvisor.Core.Measurement;

// SET STATISTICS IO ON reports one informational message per table and statement, for example:
// "Table 'Orders'. Scan count 1, logical reads 2643, physical reads 0, ..." Reads of the same table are summed.
public static partial class StatisticsIoMessages
{
    public static IReadOnlyList<TableReads> Parse(IEnumerable<string> messages) =>
        messages
            .Select(message => TableLine().Match(message))
            .Where(match => match.Success)
            .GroupBy(match => match.Groups["table"].Value, StringComparer.OrdinalIgnoreCase)
            .Select(group => new TableReads(
                group.Key,
                group.Sum(match => long.Parse(match.Groups["scans"].Value, CultureInfo.InvariantCulture)),
                group.Sum(match => long.Parse(match.Groups["reads"].Value, CultureInfo.InvariantCulture))))
            .OrderBy(table => table.Table, StringComparer.OrdinalIgnoreCase)
            .ToList();

    [GeneratedRegex(@"^Table '(?<table>[^']+)'\. Scan count (?<scans>\d+), logical reads (?<reads>\d+)")]
    private static partial Regex TableLine();
}
