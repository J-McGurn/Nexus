using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexus.Api.Authentication;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Api.Tests.Support;

/// <summary>Holds the route builder that the test endpoints were added to, so that tests can enumerate every endpoint.</summary>
internal sealed class TestEndpointRegistry
{
    public IEndpointRouteBuilder? Routes { get; set; }

    /// <summary>The route endpoints of the application and of the test host, as (method, route pattern, metadata).</summary>
    public static IReadOnlyList<RouteEndpoint> AllEndpoints(IServiceProvider services) =>
    [
        .. services.GetServices<EndpointDataSource>()
            .Concat(services.GetRequiredService<TestEndpointRegistry>().Routes!.DataSources)
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .DistinctBy(e => e),
    ];
}

public sealed record TestNoteRequest(string? Text, Guid? Id, Guid? OwnerId, Guid? UserId);

public sealed record TestNoteResponse(Guid Id, Guid OwnerId, string Text);

/// <summary>
/// Endpoints that exist only in the test host, added to the real <c>/api/v1</c> group so that they get the same
/// conventions as production endpoints (redirect handling and antiforgery).
/// </summary>
internal sealed class TestEndpointsStartupFilter(TestEndpointRegistry registry) : IStartupFilter
{
    public const string NeverPolicy = "TestNeverSatisfied";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);

        // The application calls UseRouting, which records its route builder in the application builder. Routing reads
        // the data sources when the first request arrives, so endpoints added here are part of the same pipeline as the real ones.
        var routes = (IEndpointRouteBuilder)app.Properties["__EndpointRouteBuilder"]!;
        registry.Routes = routes;
        var api = routes.MapApiV1();

        var notes = api.MapGroup("/test-notes").RequireAuthorization();
        notes.MapGet("", async (NexusDbContext db) =>
            TypedResults.Ok(await db.Set<TestNote>().OrderBy(n => n.Text).Select(n => new TestNoteResponse(n.Id, n.OwnerId, n.Text)).ToListAsync()));
        notes.MapGet("{id:guid}", async Task<Results<Ok<TestNoteResponse>, NotFound>> (Guid id, NexusDbContext db) =>
        {
            var note = await db.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == id);
            return note is null ? TypedResults.NotFound() : TypedResults.Ok(new TestNoteResponse(note.Id, note.OwnerId, note.Text));
        });
        notes.MapPost("", async (TestNoteRequest request, NexusDbContext db) =>
        {
            // The identifier is generated here. The owner is assigned by persistence from the authenticated user.
            // The request's Id, OwnerId and UserId properties exist only so that the tests can prove they are not read.
            var note = new TestNote { Id = Guid.CreateVersion7(), Text = request.Text ?? string.Empty };
            db.Add(note);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/v1/test-notes/{note.Id}", new TestNoteResponse(note.Id, note.OwnerId, note.Text));
        });
        notes.MapPut("{id:guid}", async Task<Results<Ok<TestNoteResponse>, NotFound>> (Guid id, TestNoteRequest request, NexusDbContext db) =>
        {
            var note = await db.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == id);
            if (note is null)
            {
                return TypedResults.NotFound();
            }

            note.Text = request.Text ?? string.Empty;
            await db.SaveChangesAsync();
            return TypedResults.Ok(new TestNoteResponse(note.Id, note.OwnerId, note.Text));
        });
        notes.MapDelete("{id:guid}", async Task<Results<NoContent, NotFound>> (Guid id, NexusDbContext db) =>
        {
            var note = await db.Set<TestNote>().SingleOrDefaultAsync(n => n.Id == id);
            if (note is null)
            {
                return TypedResults.NotFound();
            }

            db.Remove(note);
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });

        // The shape that the framework does not detect as an API endpoint: it would redirect without the group's setting.
        api.MapGet("/test-results-ok", () => Results.Ok(new { ok = true })).RequireAuthorization();
        api.MapGet("/test-forbidden", () => Results.Ok(new { ok = true })).RequireAuthorization(NeverPolicy);
        api.MapPost("/test-unsafe-anonymous", () => Results.Ok(new { ok = true })).AllowAnonymous();

        // Signs in without the session start time, as another sign-in path that bypassed SessionSignIn would.
        api.MapPost("/test-sign-in-without-start", async (HttpContext context, Guid userId, Microsoft.AspNetCore.Identity.SignInManager<Nexus.Infrastructure.Identity.NexusUser> signIn, Microsoft.AspNetCore.Identity.UserManager<Nexus.Infrastructure.Identity.NexusUser> users) =>
        {
            var user = await users.FindByIdAsync(userId.ToString());
            await signIn.SignInWithClaimsAsync(user!, new AuthenticationProperties { IsPersistent = true }, []);
            return Results.NoContent();
        }).AllowAnonymous();

        // Changes the security stamp of the signed-in user, as a password change would.
        api.MapPost("/test-change-security-stamp", async (HttpContext context, Microsoft.AspNetCore.Identity.UserManager<Nexus.Infrastructure.Identity.NexusUser> users) =>
        {
            var user = await users.GetUserAsync(context.User);
            await users.UpdateSecurityStampAsync(user!);
            return Results.NoContent();
        }).RequireAuthorization();
    };
}
