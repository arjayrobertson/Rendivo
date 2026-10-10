using Microsoft.AspNetCore.HttpOverrides;

namespace Rendivo.Api.Hosting;

/// <summary>
/// Behind a reverse proxy, such as Azure Container Apps' ingress, the connection comes from the proxy. With
/// <c>ForwardedHeaders:Enabled</c>, the client's address and scheme come from the <c>X-Forwarded-For</c> and
/// <c>X-Forwarded-Proto</c> headers the proxy adds, so rate limits and code send limits count per client (LIM-001,
/// GST-010). Only turn it on when every request comes through the proxy: a client reaching the API directly could
/// otherwise claim any address.
/// </summary>
internal static class ForwardedHeadersSetup
{
    public const string EnabledSetting = "ForwardedHeaders:Enabled";

    public static IServiceCollection AddRendivoForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var enabled = configuration.GetValue<bool>(EnabledSetting);
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = enabled ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto : ForwardedHeaders.None;

            // The proxy's address isn't known in advance, so any proxy is trusted; only the address it added counts.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            options.ForwardLimit = 1;
        });

        return services;
    }

    public static IApplicationBuilder UseRendivoForwardedHeaders(this IApplicationBuilder app) => app.UseForwardedHeaders();
}
