namespace Rendivo.Application.Abstractions.Requests;

/// <summary>Where the current request comes from.</summary>
public interface IClientAddress
{
    /// <summary>The client's IP address, or null if it isn't known.</summary>
    string? IpAddress { get; }
}
