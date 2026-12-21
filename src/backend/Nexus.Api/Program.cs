using Nexus.Api;
using Nexus.Api.Authentication;
using Nexus.Api.Health;
using Nexus.Api.Me;
using Nexus.Api.Preferences;
using Nexus.Api.Projects;
using Nexus.Api.RateLimiting;
using Nexus.Api.Tasks;
using Nexus.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddNexusAuthentication(builder.Environment);
builder.Services.AddNexusRateLimiting(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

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

app.Run();

public partial class Program;
