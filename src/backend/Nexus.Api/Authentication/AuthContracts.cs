namespace Nexus.Api.Authentication;

// Request types name only what a client may send. None has an identifier, owner or user ID property, and anything
// else in a request body is not read.
public sealed record RegisterRequest(string? Email, string? Password);

public sealed record SignInRequest(string? Email, string? Password);

public sealed record CurrentUserResponse(Guid Id, string Email);

public sealed record AntiforgeryTokenResponse(string Token);
