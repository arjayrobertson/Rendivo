using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Rendivo.Infrastructure.Database;

/// <summary>
/// SQL Server's <c>datetime2</c> doesn't store a kind, so values read back are marked as UTC (TIME-001). The domain
/// only creates UTC values, so they are written unchanged.
/// </summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    value => value,
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
