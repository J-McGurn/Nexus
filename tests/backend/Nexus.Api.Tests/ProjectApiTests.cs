using System.Net;
using System.Text;
using System.Text.Json;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>The project endpoints over real HTTP and a real database.</summary>
public sealed class ProjectApiTests : IDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public void Dispose() => _factory.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Creating_returns_201_with_a_location_and_a_server_generated_identifier_and_ignores_other_properties()
    {
        var (client, userId) = await _factory.NewUserAsync();
        var chosen = Guid.NewGuid();

        var response = await client.PostAsync(ProjectsPath, new
        {
            name = "  Website redesign  ",
            description = "  Q1 plan\nSecond line  ",
            id = chosen,
            ownerId = Guid.NewGuid(),
            status = "archived",
            createdUtc = "2001-01-01T00:00:00Z",
        });
        var project = await response.ReadAsync<ProjectDto>(HttpStatusCode.Created);

        Assert.Equal($"{ProjectsPath}/{project.Id}", response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.NotEqual(chosen, project.Id);
        Assert.Equal(("Website redesign", "Q1 plan\nSecond line", "active"), (project.Name, project.Description, project.Status));
        Assert.Null(project.ArchivedUtc);
        Assert.Equal(project.CreatedUtc, project.UpdatedUtc);
        Assert.True(project.CreatedUtc.Year >= 2026);
        Assert.True(uint.TryParse(project.Version, out _));
        Assert.Equal(new ProgressDto(0, 0, 0), project.Progress);
        Assert.Equal(userId, await Sql.ScalarAsync("""SELECT "OwnerId" FROM "Projects" WHERE "Id" = $1""", project.Id));

        // A later read returns exactly what the create returned.
        Assert.Equal(project, await client.GetProjectAsync(project.Id));
    }

    [Theory]
    [InlineData("""{}""", "name")]
    [InlineData("""{"name":"   "}""", "name")]
    [InlineData("""{"name":null}""", "name")]
    [InlineData("""{"name":"a\u0000b"}""", "name")]
    [InlineData("""{"name":"line\nbreak"}""", "name")]
    [InlineData("""{"name":"ok","description":"bell\u0007"}""", "description")]
    public async Task An_invalid_value_is_a_400_keyed_by_the_field(string json, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.SendAsync(HttpMethod.Post, ProjectsPath, JsonSerializer.Deserialize<JsonElement>(json));

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Lengths_are_enforced_at_the_boundary_and_the_answer_never_repeats_the_input()
    {
        var (client, _) = await _factory.NewUserAsync();

        var accepted = await client.CreateProjectAsync(new string('n', 120), new string('d', 2000));
        Assert.Equal((120, 2000), (accepted.Name.Length, accepted.Description!.Length));

        var response = await client.PostAsync(ProjectsPath, new { name = new string('q', 121), description = new string('z', 2001) });
        var body = await response.Content.ReadAsStringAsync(Ct);
        var errors = await response.ErrorsAsync();

        Assert.Equal(["description", "name"], errors.Keys.Order());
        Assert.DoesNotContain("qqqqqq", body);
        Assert.DoesNotContain("zzzzzz", body);
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_a_400_problem()
    {
        var (client, _) = await _factory.NewUserAsync();
        await client.EnsureTokenAsync();
        using var http = _factory.CreateTestClient();

        var response = await client.SendAsync(HttpMethod.Post, ProjectsPath, "not an object");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task The_list_shows_active_projects_by_default_and_can_show_archived_or_all()
    {
        var (client, _) = await _factory.NewUserAsync();
        var active = await client.CreateProjectAsync("Active one");
        var archived = await client.CreateProjectAsync("Archived one");
        await client.PostAsync($"{ProjectsPath}/{archived.Id}/archive");

        Assert.Equal([active.Id], (await client.ListProjectsAsync()).Items.Select(p => p.Id));
        Assert.Equal([active.Id], (await client.ListProjectsAsync("?status=active")).Items.Select(p => p.Id));
        Assert.Equal([archived.Id], (await client.ListProjectsAsync("?status=archived")).Items.Select(p => p.Id));
        var all = await client.ListProjectsAsync("?status=all");
        Assert.Equal((2, 1, 50, 2), (all.Items.Count, all.Page, all.PageSize, all.TotalCount));
    }

    [Fact]
    public async Task The_list_sorts_by_name_created_and_updated_in_both_directions()
    {
        var (client, _) = await _factory.NewUserAsync();
        var bravo = await client.CreateProjectAsync("bravo");
        var alpha = await client.CreateProjectAsync("Alpha");
        var charlie = await client.CreateProjectAsync("charlie");
        await client.PutAsync($"{ProjectsPath}/{bravo.Id}", new { name = "bravo", description = "touched", version = bravo.Version });

        async Task<string[]> Names(string query) => [.. (await client.ListProjectsAsync(query)).Items.Select(p => p.Name)];

        Assert.Equal(["Alpha", "bravo", "charlie"], await Names(""));
        Assert.Equal(["charlie", "bravo", "Alpha"], await Names("?sort=name&direction=desc"));
        Assert.Equal(["bravo", "Alpha", "charlie"], await Names("?sort=created"));
        Assert.Equal(["charlie", "Alpha", "bravo"], await Names("?sort=created&direction=desc"));
        Assert.Equal(["Alpha", "charlie", "bravo"], await Names("?sort=updated"));
        Assert.Equal(["bravo", "charlie", "Alpha"], await Names("?sort=updated&direction=desc"));
        Assert.Equal((alpha.Id, charlie.Id), ((await client.ListProjectsAsync()).Items[0].Id, (await client.ListProjectsAsync()).Items[2].Id));
    }

    [Fact]
    public async Task Pages_are_bounded_and_equal_names_are_ordered_by_identifier_so_that_no_row_repeats_or_is_lost()
    {
        var (client, _) = await _factory.NewUserAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await client.CreateProjectAsync("Same name")).Id);
        }

        var seen = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await client.ListProjectsAsync($"?page={page}&pageSize=2");
            Assert.Equal((page, 2, 5), (result.Page, result.PageSize, result.TotalCount));
            seen.AddRange(result.Items.Select(p => p.Id));
        }

        Assert.Equal(ids.Order(), seen);
        var beyond = await client.ListProjectsAsync("?page=9&pageSize=2");
        Assert.Equal((0, 5), (beyond.Items.Count, beyond.TotalCount));
        Assert.Empty((await client.ListProjectsAsync($"?page={int.MaxValue}&pageSize=200")).Items);
        Assert.Single((await client.ListProjectsAsync("?pageSize=1")).Items);
        Assert.Equal(5, (await client.ListProjectsAsync("?pageSize=200")).Items.Count);
    }

    [Theory]
    [InlineData("?page=0", "page")]
    [InlineData("?page=-1", "page")]
    [InlineData("?page=abc", "page")]
    [InlineData("?pageSize=0", "pageSize")]
    [InlineData("?pageSize=201", "pageSize")]
    [InlineData("?pageSize=1.5", "pageSize")]
    [InlineData("?status=Active", "status")]
    [InlineData("?status=", "status")]
    [InlineData("?sort=title", "sort")]
    [InlineData("?sort=1", "sort")]
    [InlineData("?direction=up", "direction")]
    public async Task A_bad_query_value_is_a_400_on_that_field(string query, string field)
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.GetAsync($"{ProjectsPath}{query}");

        Assert.Equal([field], (await response.ErrorsAsync()).Keys);
    }

    [Fact]
    public async Task Every_query_problem_is_reported_in_one_answer()
    {
        var (client, _) = await _factory.NewUserAsync();

        var response = await client.GetAsync($"{ProjectsPath}?status=x&sort=y&pageSize=999&q={new string('a', 101)}");

        Assert.Equal(["pageSize", "q", "sort", "status"], (await response.ErrorsAsync()).Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("web", "Website redesign")]
    [InlineData("  DESIGN  ", "Website redesign")]
    [InlineData("100%", "100% effort")]
    [InlineData("e_f", "one_five")]
    [InlineData("a\\b", "a\\b path")]
    [InlineData("ÉCO", "école")]
    [InlineData("café", "Café culture")]
    public async Task Search_matches_part_of_the_name_ignoring_case_and_takes_wildcards_literally(string search, string expected)
    {
        var (client, _) = await _factory.NewUserAsync();
        foreach (var name in new[] { "Website redesign", "100% effort", "one_five", "a\\b path", "école", "Café culture", "onexfive", "ab path" })
        {
            await client.CreateProjectAsync(name);
        }

        var result = await client.ListProjectsAsync($"?q={Uri.EscapeDataString(search)}");

        Assert.Equal([expected], result.Items.Select(p => p.Name));
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task Search_is_not_accent_insensitive_ignores_descriptions_and_respects_the_status_filter()
    {
        var (client, _) = await _factory.NewUserAsync();
        await client.CreateProjectAsync("Café", "needle in the description");
        var archived = await client.CreateProjectAsync("Old needle");
        await client.PostAsync($"{ProjectsPath}/{archived.Id}/archive");

        Assert.Empty((await client.ListProjectsAsync("?q=cafe")).Items);
        Assert.Empty((await client.ListProjectsAsync("?q=needle")).Items);
        Assert.Equal([archived.Id], (await client.ListProjectsAsync("?q=needle&status=all")).Items.Select(p => p.Id));
        Assert.Single((await client.ListProjectsAsync("?q=%20%20")).Items);
    }

    [Fact]
    public async Task Put_replaces_the_editable_fields_and_an_omitted_description_clears_it()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Before", "Has text");

        var response = await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name = " After ", version = created.Version });
        var updated = await response.ReadAsync<ProjectDto>();

        Assert.Equal(("After", null), (updated.Name, updated.Description));
        Assert.NotEqual(created.Version, updated.Version);
        Assert.True(updated.UpdatedUtc > created.UpdatedUtc);
        Assert.Equal(created.CreatedUtc, updated.CreatedUtc);
        Assert.Equal(updated, await client.GetProjectAsync(created.Id));
    }

    [Fact]
    public async Task A_stale_version_is_409_even_when_the_request_would_change_nothing_and_the_fresh_one_succeeds()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Name");
        var current = await (await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name = "Changed", version = created.Version }))
            .ReadAsync<ProjectDto>();

        foreach (var name in new[] { "Mine", "Changed" })
        {
            var stale = await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name, version = created.Version });
            var problem = await stale.ReadAsync<JsonElement>(HttpStatusCode.Conflict);
            Assert.Equal("concurrency_conflict", problem.GetProperty("code").GetString());
            Assert.Equal("application/problem+json", stale.Content.Headers.ContentType?.MediaType);
        }

        Assert.Equal(current, await client.GetProjectAsync(created.Id));
        Assert.Equal(HttpStatusCode.OK,
            (await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name = "Mine", version = current.Version })).StatusCode);
    }

    [Fact]
    public async Task An_update_that_changes_nothing_keeps_the_version_and_the_timestamp()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Name", "Text");

        var same = await (await client.PutAsync(
            $"{ProjectsPath}/{created.Id}", new { name = "Name", description = "Text", version = created.Version })).ReadAsync<ProjectDto>();

        Assert.Equal(created, same);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("-5")]
    public async Task Put_needs_a_version_that_is_a_number(string? version)
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Name");

        var response = await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name = "New", version });

        Assert.Equal(["version"], (await response.ErrorsAsync()).Keys);
        Assert.Equal("Name", (await client.GetProjectAsync(created.Id)).Name);
    }

    [Fact]
    public async Task Archiving_and_unarchiving_are_idempotent_and_need_no_version()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Name");

        async Task<ProjectDto> Act(string action) =>
            await (await client.PostAsync($"{ProjectsPath}/{created.Id}/{action}")).ReadAsync<ProjectDto>();

        var untouched = await Act("unarchive");
        Assert.Equal(created, untouched);

        var archived = await Act("archive");
        Assert.Equal("archived", archived.Status);
        Assert.Equal(archived.UpdatedUtc, archived.ArchivedUtc);
        Assert.NotEqual(created.Version, archived.Version);
        Assert.Equal(archived, await Act("archive"));

        // An archived project can still be edited.
        var edited = await (await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name = "Still editable", version = archived.Version }))
            .ReadAsync<ProjectDto>();
        Assert.Equal("archived", edited.Status);

        var restored = await Act("unarchive");
        Assert.Equal(("active", null), (restored.Status, restored.ArchivedUtc));
        // Returning to an earlier state still gives a new version.
        Assert.NotEqual(created.Version, restored.Version);
    }

    [Fact]
    public async Task Deleting_answers_204_and_afterwards_the_project_is_404()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Name");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{ProjectsPath}/{created.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{ProjectsPath}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{ProjectsPath}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{ProjectsPath}/{created.Id}/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsync($"{ProjectsPath}/{created.Id}", new { name = "x", version = "1" })).StatusCode);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("GET", "/{id}")]
    [InlineData("PUT", "/{id}")]
    [InlineData("DELETE", "/{id}")]
    [InlineData("POST", "/{id}/archive")]
    [InlineData("POST", "/{id}/unarchive")]
    public async Task Every_route_needs_a_session(string method, string path)
    {
        using var client = _factory.CreateTestClient();

        var response = await client.SendAsync(
            new HttpMethod(method), ProjectsPath + path.Replace("{id}", Guid.NewGuid().ToString()), method is "POST" or "PUT" ? new { } : null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_signed_out_client_can_no_longer_read_and_a_malformed_identifier_is_404()
    {
        var (client, _) = await _factory.NewUserAsync();
        var created = await client.CreateProjectAsync("Name");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{ProjectsPath}/not-a-guid")).StatusCode);
        await client.SignOutAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{ProjectsPath}/{created.Id}")).StatusCode);
    }

    [Fact]
    public async Task The_open_api_document_describes_the_project_and_task_routes()
    {
        await using var factory = new NexusApiFactory(TestDatabase.Unreachable, "Development");
        using var client = factory.CreateClient();

        var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", Ct)).RootElement;
        var paths = document.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();

        foreach (var path in new[]
        {
            "/api/v1/projects", "/api/v1/projects/{id}", "/api/v1/projects/{id}/archive", "/api/v1/projects/{id}/unarchive",
            "/api/v1/tasks", "/api/v1/tasks/{id}", "/api/v1/tasks/{id}/moves", "/api/v1/tasks/{id}/comments",
            "/api/v1/tasks/{id}/history", "/api/v1/projects/{id}/activity", "/api/v1/projects/key-suggestion",
        })
        {
            Assert.Contains(path, paths);
        }
    }
}
