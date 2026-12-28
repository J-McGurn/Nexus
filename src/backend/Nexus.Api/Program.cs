using Nexus.Api;
using Nexus.Api.Authentication;
using Nexus.Api.Calendars;
using Nexus.Api.Health;
using Nexus.Api.Me;
using Nexus.Api.Notes;
using Nexus.Api.Preferences;
using Nexus.Api.Projects;
using Nexus.Api.RateLimiting;
using Nexus.Api.Tasks;
using Nexus.Application.Notes;
using Nexus.Domain.Notes;
using Nexus.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddNexusAuthentication(builder.Environment);
builder.Services.AddNexusRateLimiting(builder.Configuration);
builder.Services.AddNexusGoogleCalendar(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddOptions<NoteAttachmentOptions>()
    .Bind(builder.Configuration.GetSection(NoteAttachmentOptions.SectionName))
    .Validate(
        options => options.MaxImageBytes is > 0 and <= 100 * 1024 * 1024
            && options.MaxFileBytes is > 0 and <= 100 * 1024 * 1024
            && options.AccountQuotaBytes > 0
            && options.UnreferencedGraceHours is >= 1 and <= 24 * 365,
        "Each attachment limit must be above 0 (at most 100 MB a file), and the grace period between 1 hour and a year.")
    .ValidateOnStart();

// A note's document is nested more deeply than the serialiser allows by default.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.MaxDepth = NoteContentDocument.JsonMaxDepth + 8);

var app = builder.Build();

app.UseNexusForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Registration is on in Development and off elsewhere. When it is off, the endpoint is not mapped.
var registrationEnabled = app.Configuration.GetValue<bool>("Registration:Enabled");

// Order matters: routing selects the endpoint, so that the rate limiter and authorization can read its metadata.
// Authentication must run before authorization, and both before the endpoint runs.
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

var api = app.MapApiV1();
api.MapHealthEndpoints();
api.MapAuthEndpoints(registrationEnabled);
api.MapMeEndpoints().MapPreferencesEndpoints();
api.MapProjectEndpoints();
api.MapTaskEndpoints();
api.MapNoteEndpoints();
api.MapCalendarEndpoints();
api.MapGoogleEndpoints(app.Configuration.GetValue<bool>("Calendar:Push:Enabled"));

app.Run();

public partial class Program;
