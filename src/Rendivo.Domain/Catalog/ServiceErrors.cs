using Rendivo.Domain.Common;

namespace Rendivo.Domain.Catalog;

/// <summary>Service error codes from docs/specification.md § 8.</summary>
public static class ServiceErrors
{
    public static readonly Error NotFound = Error.NotFound("Service.NotFound", "We couldn't find this service.");
}
