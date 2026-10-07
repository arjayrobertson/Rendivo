using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Rendivo.Infrastructure.Database.Configurations;

internal static class Converters
{
    /// <summary>Durations are stored as whole minutes: SQL Server's <c>time</c> type can't hold more than 24 hours.</summary>
    public static readonly ValueConverter<TimeSpan, int> WholeMinutes = new(
        duration => (int)duration.TotalMinutes,
        minutes => TimeSpan.FromMinutes(minutes));
}
