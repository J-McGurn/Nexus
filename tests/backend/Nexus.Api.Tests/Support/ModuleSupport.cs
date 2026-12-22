using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Nexus.Application.Notes;
using Nexus.Infrastructure.Identity;
using Nexus.Infrastructure.Notes;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Projects;
using Nexus.Infrastructure.Tasks;

namespace Nexus.Api.Tests.Support;

internal sealed record ProgressDto(int TotalTasks, int CompletedTasks, int Percent);

internal sealed record CountsDto(int ToDo, int InProgress, int Blocked, int Done, int Cancelled);

internal sealed record KpiDto(string Key, string Title, string Format, int Value, string? Detail);

internal sealed record ProjectDto(
    Guid Id,
    string Name,
    string? Description,
    string Status,
    string KeyPrefix,
    bool KeyPrefixLocked,
    DateOnly? TargetDate,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ArchivedUtc,
    string Version,
    ProgressDto Progress,
    CountsDto StatusCounts,
    List<KpiDto>? Kpis);

internal sealed record MoveDto(string Move, string To, string Control, bool NeedsReason);

internal sealed record HistoryDto(
    Guid Id,
    Guid TaskId,
    string TaskKey,
    string TaskTitle,
    string Kind,
    string? Field,
    string? OldValue,
    string? NewValue,
    string? Move,
    string? Reason,
    string? ProjectName,
    int? Priority,
    DateTimeOffset OccurredUtc);

internal sealed record CommentDto(Guid Id, string Text, DateTimeOffset CreatedUtc, DateTimeOffset? EditedUtc, string Version);

internal sealed record FeedDto(string Type, CommentDto? Comment, HistoryDto? Change);

internal sealed record TaskDto(
    Guid Id,
    string Key,
    string Title,
    string? Description,
    string Status,
    string? StatusReason,
    int Priority,
    DateOnly? StartDate,
    DateOnly? DueDate,
    Guid? ProjectId,
    string? ProjectName,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Version,
    List<MoveDto> Moves)
{
    // Records compare lists by reference, so two reads of the same task are compared without the moves, which
    // follow from the status.
    public bool Equals(TaskDto? other) =>
        other is not null && (this with { Moves = [] }).Fields() == (other with { Moves = [] }).Fields();

    public override int GetHashCode() => Id.GetHashCode();

    private (Guid, string, string, string?, string, string?, int, DateOnly?, DateOnly?, Guid?, string?, DateTimeOffset?, DateTimeOffset, DateTimeOffset, string) Fields() =>
        (Id, Key, Title, Description, Status, StatusReason, Priority, StartDate, DueDate, ProjectId, ProjectName, CompletedUtc, CreatedUtc, UpdatedUtc, Version);
}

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

    public static async Task<ProjectDto> CreateProjectAsync(
        this TestClient client, string name, string? description = null, string? keyPrefix = null) =>
        await (await client.PostAsync(ProjectsPath, new { name, description, keyPrefix })).ReadAsync<ProjectDto>(HttpStatusCode.Created);

    public static async Task<TaskDto> CreateTaskAsync(
        this TestClient client,
        string title,
        Guid? projectId = null,
        int? priority = null,
        string? dueDate = null,
        string? description = null,
        string? startDate = null) =>
        await (await client.PostAsync(TasksPath, new { title, description, projectId, priority, dueDate, startDate }))
            .ReadAsync<TaskDto>(HttpStatusCode.Created);

    public static async Task<ProjectDto> GetProjectAsync(this TestClient client, Guid id) =>
        await (await client.GetAsync($"{ProjectsPath}/{id}")).ReadAsync<ProjectDto>();

    public static async Task<TaskDto> GetTaskAsync(this TestClient client, Guid id) =>
        await (await client.GetAsync($"{TasksPath}/{id}")).ReadAsync<TaskDto>();

    public static async Task<PageDto<ProjectDto>> ListProjectsAsync(this TestClient client, string query = "") =>
        await (await client.GetAsync($"{ProjectsPath}{query}")).ReadAsync<PageDto<ProjectDto>>();

    public static async Task<PageDto<TaskDto>> ListTasksAsync(this TestClient client, string query = "") =>
        await (await client.GetAsync($"{TasksPath}{query}")).ReadAsync<PageDto<TaskDto>>();

    public static async Task<TaskDto> MoveTaskAsync(this TestClient client, Guid id, string move, string? reason = null) =>
        await (await client.PostAsync($"{TasksPath}/{id}/moves", new { move, reason })).ReadAsync<TaskDto>();

    /// <summary>Starts and completes a task, as the workflow requires.</summary>
    public static async Task<TaskDto> CompleteTaskAsync(this TestClient client, Guid id)
    {
        await client.MoveTaskAsync(id, "start");
        return await client.MoveTaskAsync(id, "complete");
    }

    public static async Task<List<HistoryDto>> HistoryAsync(this TestClient client, Guid taskId) =>
        (await (await client.GetAsync($"{TasksPath}/{taskId}/history?pageSize=200")).ReadAsync<PageDto<HistoryDto>>()).Items;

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

    public static TaskKeys TaskKeys(NexusDbContext db, Guid userId) => new(db, new FixedCurrentUser(userId));

    public static TaskService TaskService(NexusDbContext db, Guid userId) =>
        new(db, new FixedCurrentUser(userId), TimeProvider.System, TaskKeys(db, userId));

    public static ProjectService ProjectService(NexusDbContext db, Guid userId) =>
        new(db, new FixedCurrentUser(userId), TimeProvider.System, TaskService(db, userId), TaskKeys(db, userId),
            NoteService(db, userId));

    public static NoteService NoteService(NexusDbContext db, Guid userId) =>
        new(db, new FixedCurrentUser(userId), TimeProvider.System, Options.Create(new NoteAttachmentOptions()));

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

    /// <summary>Takes the next number of a prefix, creating its space if needed.</summary>
    private static async Task<int> NumberAsync(Guid owner, string prefix) =>
        (int)(await Sql.ScalarAsync(
            """
            INSERT INTO "TaskKeySpaces" ("OwnerId", "Prefix", "LastNumber") VALUES ($1, $2, 1)
            ON CONFLICT ("OwnerId", "Prefix") DO UPDATE SET "LastNumber" = "TaskKeySpaces"."LastNumber" + 1
            RETURNING "LastNumber"
            """,
            owner, prefix))!;

    public static async Task<Guid> ProjectOfAsync(Guid owner, string name = "Project")
    {
        var id = Guid.CreateVersion7();
        var prefix = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await Sql.ExecuteAsync(
            """INSERT INTO "TaskKeySpaces" ("OwnerId", "Prefix", "LastNumber") VALUES ($1, $2, 0)""", owner, prefix);
        await Sql.ExecuteAsync(
            """INSERT INTO "Projects" ("Id", "OwnerId", "Name", "Status", "KeyPrefix", "CreatedUtc", "UpdatedUtc") VALUES ($1, $2, $3, 'Active', $4, now(), now())""",
            id, owner, name, prefix);
        return id;
    }

    public static async Task<Guid> TaskOfAsync(Guid owner, Guid? projectId = null, string title = "Task")
    {
        var id = Guid.CreateVersion7();
        var number = await NumberAsync(owner, "TASK");
        await Sql.ExecuteAsync(
            """INSERT INTO "Tasks" ("Id", "OwnerId", "ProjectId", "Title", "Status", "KeyPrefix", "KeyNumber", "CreatedUtc", "UpdatedUtc") VALUES ($1, $2, $3, $4, 0, 'TASK', $5, now(), now())""",
            id, owner, (object?)projectId ?? DBNull.Value, title, number);
        return id;
    }
}
