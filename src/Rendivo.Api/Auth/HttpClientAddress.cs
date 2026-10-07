using Rendivo.Application.Abstractions.Requests;

namespace Rendivo.Api.Auth;

/// <summary>
/// The connection's remote address. Behind a reverse proxy, configure the forwarded headers middleware so this is the
/// client's address rather than the proxy's.
/// </summary>
internal sealed class HttpClientAddress(IHttpContextAccessor httpContextAccessor) : IClientAddress
{
    public string? IpAddress
    {
        get
        {
            var address = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress;
            return (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString();
        }
    }
}
