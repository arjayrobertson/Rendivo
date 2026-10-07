using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Rendivo.Application.Auth;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>Helpers for calling the API the way a client does.</summary>
internal static class TestApi
{
    public const string Password = "correct horse battery";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>A slug no other test uses, such as <c>clinic-1f2e3d4c5b6a</c>.</summary>
    public static string UniqueSlug(string prefix = "clinic") => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 13)];

    public static string UniqueEmail(string name = "owner") => $"{name}-{Guid.NewGuid():N}@example.com";

    /// <summary>Registers a business (as a new owner unless <paramref name="email"/> is an existing account's).</summary>
    public static async Task<SessionResponse> RegisterAsync(
        this HttpClient client,
        string? slug = null,
        string? email = null,
        string password = Password)
    {
        slug ??= UniqueSlug();
        var response = await client.SendAsync(HttpMethod.Post, "/tenants", new
        {
            businessName = $"Clinic {slug}",
            slug,
            email = email ?? UniqueEmail(),
            password,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<SessionResponse>();
    }

    public static async Task<SessionResponse> SignInAsync(this HttpClient client, string email, string? tenantSlug = null, string password = Password)
    {
        var response = await client.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email, password, tenantSlug });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<SessionResponse>();
    }

    public static Task<HttpResponseMessage> SendAsync(
        this HttpClient client,
        HttpMethod method,
        string path,
        object? body = null,
        string? token = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request, CancellationToken);
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json, CancellationToken))!;

    /// <summary>The <c>code</c> of a Problem Details response (docs/specification.md § 8).</summary>
    public static async Task<string?> ProblemCodeAsync(this HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));

        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    /// <summary>The claims in an access token, without validating it.</summary>
    public static IReadOnlyDictionary<string, string> Claims(string accessToken) =>
        new JsonWebToken(accessToken).Claims
            .GroupBy(claim => claim.Type)
            .ToDictionary(group => group.Key, group => group.First().Value);

    /// <summary>Makes a user a platform admin the way operators do: directly in the database.</summary>
    public static async Task MakePlatformAdminAsync(this SqlServerFixture sqlServer, string email)
    {
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        await db.Database.ExecuteSqlAsync($"UPDATE Users SET IsPlatformAdmin = 1 WHERE Email = {email}", CancellationToken);
    }
}
