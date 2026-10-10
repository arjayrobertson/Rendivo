using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Rendivo.Api.Errors;

namespace Rendivo.Api.RateLimiting;

/// <summary>The <c>RateLimiting</c> configuration section (LIM-001, LIM-002).</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Endpoints that don't need sign-in, together.</summary>
    public WindowLimit Public { get; set; } = new() { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) };

    /// <summary>Signing in and creating accounts, which check or set a password.</summary>
    public WindowLimit Accounts { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) };

    public sealed class WindowLimit
    {
        /// <summary>Requests allowed from one IP address in any <see cref="Window"/>.</summary>
        public int PermitLimit { get; set; }

        public TimeSpan Window { get; set; }

        internal bool IsValid() => PermitLimit > 0 && Window >= TimeSpan.FromSeconds(1);
    }
}

/// <summary>
/// Limits requests per client IP address with ASP.NET Core's rate limiter (decision #96). Every endpoint that doesn't
/// need sign-in names a policy; a test checks it.
/// </summary>
internal static class RateLimits
{
    /// <summary>Endpoints that don't need sign-in (LIM-001).</summary>
    public const string Public = "public";

    /// <summary>Signing in and creating accounts (LIM-002).</summary>
    public const string Accounts = "accounts";

    // Each window slides in steps of a sixth, so a burst at a window's edge can't double the limit.
    private const int SegmentsPerWindow = 6;

    public static IServiceCollection AddRendivoRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .Validate(options => options.Public.IsValid(), "RateLimiting:Public needs a positive PermitLimit and a Window of at least a second.")
            .Validate(options => options.Accounts.IsValid(), "RateLimiting:Accounts needs a positive PermitLimit and a Window of at least a second.")
            .ValidateOnStart();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(Public, context => PerClientAddress(context, limits => limits.Public));
            limiter.AddPolicy(Accounts, context => PerClientAddress(context, limits => limits.Accounts));
            limiter.OnRejected = WriteRejectionAsync;
        });

        return services;
    }

    /// <summary>Requires the public policy: for an endpoint that doesn't need sign-in.</summary>
    public static RouteHandlerBuilder RequirePublicRateLimit(this RouteHandlerBuilder builder) =>
        builder.RequireRateLimiting(Public).ProducesRateLimited();

    /// <summary>Requires the accounts policy: for signing in, or creating an account.</summary>
    public static RouteHandlerBuilder RequireAccountsRateLimit(this RouteHandlerBuilder builder) =>
        builder.RequireRateLimiting(Accounts).ProducesRateLimited();

    // Documents the 429, unless the endpoint does already, such as for its code send limits (GST-010).
    private static RouteHandlerBuilder ProducesRateLimited(this RouteHandlerBuilder builder)
    {
        builder.Finally(endpoint =>
        {
            if (!endpoint.Metadata.OfType<IProducesResponseTypeMetadata>().Any(produces => produces.StatusCode == StatusCodes.Status429TooManyRequests))
            {
                endpoint.Metadata.Add(new ProducesResponseTypeMetadata(
                    StatusCodes.Status429TooManyRequests, typeof(ProblemDetails), ["application/problem+json"]));
            }
        });

        return builder;
    }

    private static RateLimitPartition<string> PerClientAddress(
        HttpContext context,
        Func<RateLimitingOptions, RateLimitingOptions.WindowLimit> select)
    {
        var limit = select(context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value);
        return RateLimitPartition.GetSlidingWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = limit.PermitLimit,
                Window = limit.Window,
                SegmentsPerWindow = SegmentsPerWindow,
                QueueLimit = 0,
            });
    }

    /// <summary>A <c>RateLimited</c> problem with <c>Retry-After</c> in whole seconds (LIM-003).</summary>
    private static async ValueTask WriteRejectionAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        var http = rejected.HttpContext;
        var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : TimeSpan.FromSeconds(1);
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Detail = "Please wait a moment and try again.",
                Extensions = { [ProblemCodes.ExtensionKey] = ProblemCodes.ForStatus(StatusCodes.Status429TooManyRequests) },
            },
        });
    }
}
