using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Nexus.Infrastructure.Identity;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Projects;
using Nexus.Infrastructure.Tasks;

namespace Nexus.Api.Tests.Support;

internal sealed record ProgressDto(int TotalTasks, int CompletedTasks, int Percent);

internal sealed record ProjectDto(
    Guid Id,
    string Name,
    string? Description,
    string Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ArchivedUtc,
    string Version,
    ProgressDto Progress);

internal sealed record TaskDto(
    Guid Id,
    string Title,
    string? Description,
    string Status,
    string Priority,
    DateOnly? DueDate,
    Guid? ProjectId,
    string? ProjectName,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version);

internal sealed record PageDto<T>(List<T> Items, int Page, int PageSize, int TotalCount);

/// <summary>Short forms of the requests that the project and task tests make, each asserting that it succeeded.</summary>
internal static class ModuleRequests
{
    public const string ProjectsPath = "/api/v1/projects";
    public const string TasksPath = "/api/v1/tasks";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<(TestClient Client, Guid UserId)> NewUserAsync(this NexusApiFactory factory)
    {
        var client = factory.CreateTestClient();
        var (id, _) = await client.RegisterNewUserAsync();
        return (client, id);
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected}, got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, JsonSerializerOptions.Web)!;
    }

    public static async Task<ProjectDto> CreateProjectAsync(this TestClient client, string name, string? description = null) =>
        await (await client.PostAsync(ProjectsPath, new { name, description })).ReadAsync<ProjectDto>(HttpStatusCode.Created);

    public static async Task<TaskDto> CreateTaskAsync(
        this TestClient client,
        string title,
        Guid? projectId = null,
        string? priority = null,
        string? dueDate = null,
        string? description = null) =>
        await (await client.PostAsync(TasksPath, new { title, description, projectId, priority, dueDate }))
            .ReadAsync<TaskDto>(HttpStatusCode.Created);

    public static async Task<ProjectDto> GetProjectAsync(this TestClient client, Guid id) =>
        await (await client.GetAsync($"{ProjectsPath}/{id}")).ReadAsync<ProjectDto>();

    public static async Task<TaskDto> GetTaskAsync(this TestClient client, Guid id) =>
        await (await client.GetAsync($"{TasksPath}/{id}")).ReadAsync<TaskDto>();

    public static async Task<PageDto<ProjectDto>> ListProjectsAsync(this TestClient client, string query = "") =>
        await (await client.GetAsync($"{ProjectsPath}{query}")).ReadAsync<PageDto<ProjectDto>>();

    public static async Task<PageDto<TaskDto>> ListTasksAsync(this TestClient client, string query = "") =>
        await (await client.GetAsync($"{TasksPath}{query}")).ReadAsync<PageDto<TaskDto>>();

    public static async Task<TaskDto> CompleteTaskAsync(this TestClient client, Guid id) =>
        await (await client.PostAsync($"{TasksPath}/{id}/complete")).ReadAsync<TaskDto>();

    /// <summary>The field errors of a validation answer, which must be a 400 Problem Details.</summary>
    public static async Task<Dictionary<string, string[]>> ErrorsAsync(this HttpResponseMessage response)
    {
        var body = await response.ReadAsync<JsonElement>(HttpStatusCode.BadRequest);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return body.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
    }

    /// <summary>The body without the trace identifier, which differs between any two requests.</summary>
    public static async Task<string> NormalisedBodyAsync(this HttpResponseMessage response)
    {
        var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(await response.Content.ReadAsStringAsync(Ct))!;
        body.Remove("traceId");
        return JsonSerializer.Serialize(body);
    }
}

/// <summary>Reads and writes with SQL, so that a check does not depend on the code under test.</summary>
internal static class Sql
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<List<object?[]>> QueryAsync(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = Command(connection, sql, parameters);
        var rows = new List<object?[]>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            var row = new object?[reader.FieldCount];
            for (var i = 0; i < row.Length; i++)
            {
                row[i] = await reader.IsDBNullAsync(i, Ct) ? null : reader.GetValue(i);
            }

            rows.Add(row);
        }

        return rows;
    }

    public static async Task<object?> ScalarAsync(string sql, params object[] parameters) =>
        (await QueryAsync(sql, parameters))[0][0];

    public static async Task<int> ExecuteAsync(string sql, params object[] parameters)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = Command(connection, sql, parameters);
        return await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Parameters are <c>$1</c>, <c>$2</c> and so on.</summary>
    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        return command;
    }
}

/// <summary>Builds the database context and the services without the API, acting as a chosen user.</summary>
internal static class DataLayer
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static NexusDbContext Context(Guid? userId, Action<DbContextOptionsBuilder>? configure = null)
    {
        var options = new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(TestDatabase.ConnectionString);
        TestDatabase.ConfigureModel(options);
        configure?.Invoke(options);
        return new NexusDbContext(options.Options, new FixedCurrentUser(userId));
    }

    public static TaskService TaskService(NexusDbContext db, Guid userId) =>
        new(db, new FixedCurrentUser(userId), TimeProvider.System);

    public static ProjectService ProjectService(NexusDbContext db, Guid userId) =>
        new(db, new FixedCurrentUser(userId), TimeProvider.System, TaskService(db, userId));

    public static async Task<Guid> NewUserAsync()
    {
        await using var db = Context(null);
        var id = Guid.CreateVersion7();
        var email = TestClient.NewEmail();
        db.Users.Add(new NexusUser
        {
            Id = id,
            UserName = email,
            Email = email,
            NormalizedUserName = email.ToUpperInvariant(),
            NormalizedEmail = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        });
        await db.SaveChangesAsync(Ct);
        return id;
    }

    public static async Task<Guid> ProjectOfAsync(Guid owner, string name = "Project")
    {
        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(
            """INSERT INTO "Projects" ("Id", "OwnerId", "Name", "Status", "CreatedUtc", "UpdatedUtc") VALUES ($1, $2, $3, 'Active', now(), now())""",
            id, owner, name);
        return id;
    }

    public static async Task<Guid> TaskOfAsync(Guid owner, Guid? projectId = null, string title = "Task")
    {
        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(
            """INSERT INTO "Tasks" ("Id", "OwnerId", "ProjectId", "Title", "Status", "CreatedUtc", "UpdatedUtc") VALUES ($1, $2, $3, $4, 'Open', now(), now())""",
            id, owner, (object?)projectId ?? DBNull.Value, title);
        return id;
    }
}
