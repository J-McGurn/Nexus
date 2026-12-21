using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Nexus.Api.RateLimiting;
using Nexus.Api.Security;
using Nexus.Application.Identity;
using Nexus.Infrastructure.Identity;

namespace Nexus.Api.Authentication;

public static class AuthEndpoints
{
    public const string InvalidCredentialsCode = "invalid_credentials";
    public const string EmailRegisteredCode = "email_already_registered";

    private const string Category = "Nexus.Api.Authentication";

    /// <summary>
    /// Maps the antiforgery token, sign-in and sign-out endpoints, and registration only when
    /// <c>Registration:Enabled</c> is true. A disabled registration endpoint is not mapped, so it does not exist.
    /// </summary>
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api, bool registrationEnabled)
    {
        var auth = api.MapGroup("/auth").AddEndpointFilter<NoStoreEndpointFilter>();

        auth.MapGet("/antiforgery", GetAntiforgeryToken)
            .WithName("GetAntiforgeryToken")
            .WithSummary("Issues an antiforgery token for the current identity.");

        auth.MapPost("/sign-in", SignInAsync)
            .RequireRateLimiting(RateLimitingExtensions.SignInPolicy)
            .WithName("SignIn")
            .WithSummary("Signs in with an email address and password.");

        auth.MapPost("/sign-out", SignOutAsync)
            .WithName("SignOut")
            .WithSummary("Ends the session. Safe to call when there is none.");

        if (registrationEnabled)
        {
            auth.MapPost("/register", RegisterAsync)
                .RequireRateLimiting(RateLimitingExtensions.RegistrationPolicy)
                .WithName("Register")
                .WithSummary("Creates an account and signs in.");
        }

        return api;
    }

    private static IResult GetAntiforgeryToken(HttpContext context, IAntiforgery antiforgery)
    {
        // Sets the HttpOnly antiforgery cookie, and returns the request token for the header. The token is bound
        // to the identity of this request, so the client asks again after signing in or out.
        var tokens = antiforgery.GetAndStoreTokens(context);
        return TypedResults.Ok(new AntiforgeryTokenResponse(tokens.RequestToken!));
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        IAccountRegistrar registrar,
        UserManager<NexusUser> userManager,
        SessionSignIn sessionSignIn,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(Category);
        var result = await registrar.RegisterAsync(request.Email ?? string.Empty, request.Password ?? string.Empty, cancellationToken);

        switch (result)
        {
            case RegistrationResult.Created created:
                var user = await userManager.FindByIdAsync(created.UserId.ToString());
                if (user is null)
                {
                    throw new InvalidOperationException("The account that was just created could not be found.");
                }

                await sessionSignIn.SignInAsync(user);
                logger.LogInformation("Account {UserId} registered and signed in.", created.UserId);
                return TypedResults.Created("/api/v1/me", new CurrentUserResponse(created.UserId, created.Email));

            case RegistrationResult.EmailTaken:
                // Known limitation, accepted for now and documented: registration reveals that an address is registered.
                logger.LogInformation("Registration refused: the address is already registered.");
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Email address already registered",
                    detail: "An account with this email address already exists.",
                    extensions: new Dictionary<string, object?> { ["code"] = EmailRegisteredCode });

            case RegistrationResult.Invalid invalid:
                logger.LogInformation("Registration refused: the input broke a rule ({Fields}).", string.Join(',', invalid.Errors.Keys));
                return TypedResults.ValidationProblem(invalid.Errors.ToDictionary(e => e.Key, e => e.Value));

            default:
                throw new InvalidOperationException("Unknown registration result.");
        }
    }

    private static async Task<IResult> SignInAsync(
        SignInRequest request,
        UserManager<NexusUser> userManager,
        SignInManager<NexusUser> signInManager,
        SessionSignIn sessionSignIn,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(Category);

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            errors["email"] = ["Enter your email address."];
        }

        // The maximum is checked here, before the user store or the password hasher is touched, and it does not
        // depend on whether the account exists. The password is only measured, never trimmed or truncated.
        if (string.IsNullOrEmpty(request.Password))
        {
            errors["password"] = ["Enter your password."];
        }
        else if (request.Password.Length > PasswordPolicy.MaximumLength)
        {
            errors["password"] = [PasswordPolicy.TooLongMessage];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        NexusUser? user = null;
        if (EmailAddressRules.TryNormalise(request.Email, out var address))
        {
            user = await userManager.FindByNameAsync(address);
        }

        if (user is null)
        {
            // Hash anyway, so that an unknown account is not noticeably faster than a wrong password.
            userManager.PasswordHasher.HashPassword(new NexusUser(), request.Password!);
            logger.LogWarning("Sign-in failed ({Reason}).", "unknown account");
            return InvalidCredentials();
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password!, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            // Wrong password, locked out and unknown account all return the same response. The log keeps the reason.
            logger.LogWarning("Sign-in failed ({Reason}) for account {UserId}.", result.IsLockedOut ? "locked out" : "wrong password", user.Id);
            return InvalidCredentials();
        }

        await sessionSignIn.SignInAsync(user);
        logger.LogInformation("Account {UserId} signed in.", user.Id);
        return TypedResults.Ok(new CurrentUserResponse(user.Id, user.Email!));
    }

    private static async Task<IResult> SignOutAsync(SignInManager<NexusUser> signInManager, ILoggerFactory loggerFactory)
    {
        // Clears the session cookie. This works without a session, so a client with an expired one can finish.
        await signInManager.SignOutAsync();
        loggerFactory.CreateLogger(Category).LogInformation("A session was signed out.");
        return TypedResults.NoContent();
    }

    private static IResult InvalidCredentials() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: "Sign-in failed",
            detail: "The email address or password is not correct.",
            extensions: new Dictionary<string, object?> { ["code"] = InvalidCredentialsCode });
}
