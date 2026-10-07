namespace Rendivo.Application.Auth;

/// <summary>Rules for the password of a new account (AUTH-009). Length is the only rule; any characters are allowed.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;
}
