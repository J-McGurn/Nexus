using System.Net;
using Nexus.Api.Tests.Support;
using static Nexus.Api.Tests.Support.CalendarRequests;
using static Nexus.Api.Tests.Support.ModuleRequests;

namespace Nexus.Api.Tests;

/// <summary>One user can never see, change or refer to another user's calendar data.</summary>
public sealed class CalendarIsolationTests : IAsyncDisposable
{
    private readonly NexusApiFactory _factory = new(TestDatabase.ConnectionString);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Another_users_calendars_events_and_dates_are_not_found()
    {
        var (owner, _) = await _factory.NewUserAsync();
        var (other, _) = await _factory.NewUserAsync();
        var calendar = (await owner.CalendarsAsync())[0];
        var created = await owner.CreateAllDayEventAsync(calendar.Id, "Private", "2027-06-23", "2027-06-24");
        var task = await owner.CreateTaskAsync("Private task", dueDate: "2027-06-23");
        var project = await (await owner.PostAsync(ProjectsPath, new { name = "Private project", targetDate = "2027-06-23" }))
            .ReadAsync<ProjectDto>(HttpStatusCode.Created);
        var path = $"{EventsPath}/{created.Id}";

        Assert.DoesNotContain(await other.CalendarsAsync(), c => c.Id == calendar.Id);
        Assert.Empty((await other.ItemsAsync("2027-06-01T00:00:00Z", "2027-07-01T00:00:00Z")).Items);

        var answers = new[]
        {
            await other.PutAsync($"{CalendarsPath}/{calendar.Id}", new { isVisible = false, colourKey = "rose", sortOrder = 0, version = calendar.Version }),
            await other.GetAsync(path),
            await other.PutAsync(path, new { title = "Taken", allDay = true, startDate = "2027-06-23", endDate = "2027-06-24", version = created.Version }),
            await other.PostAsync($"{path}/reschedule", new { startDate = "2027-06-25", endDate = "2027-06-26", version = created.Version }),
            await other.DeleteAsync($"{path}?version={created.Version}"),
            await other.PostAsync($"{TasksPath}/{task.Id}/due-date", new { dueDate = "2027-07-01", version = task.Version }),
            await other.PostAsync($"{ProjectsPath}/{project.Id}/target-date", new { targetDate = "2027-07-01", version = project.Version }),
        };
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode));

        var mine = await owner.ItemsAsync("2027-06-01T00:00:00Z", "2027-07-01T00:00:00Z");
        Assert.Equal(["Private", "Private project", "Private task"], mine.Items.Select(i => i.Title).Order(StringComparer.Ordinal));
        Assert.All(mine.Items, item => Assert.Equal(new DateOnly(2027, 6, 23), item.StartDate));
        Assert.Equal(calendar, (await owner.CalendarsAsync())[0]);
    }

    [Fact]
    public async Task Another_users_calendar_cannot_be_named_when_creating_an_event()
    {
        var (owner, _) = await _factory.NewUserAsync();
        var (other, _) = await _factory.NewUserAsync();
        var theirs = await owner.PersonalCalendarAsync();
        object Body(Guid calendarId) => new { calendarId, title = "x", allDay = true, startDate = "2027-06-23", endDate = "2027-06-24" };

        var foreign = await other.PostAsync(EventsPath, Body(theirs));
        var missing = await other.PostAsync(EventsPath, Body(Guid.CreateVersion7()));

        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.Equal(await missing.NormalisedBodyAsync(), await foreign.NormalisedBodyAsync());
        Assert.Equal(0L, await Sql.ScalarAsync("""SELECT count(*) FROM "CalendarEvents" WHERE "CalendarId" = $1""", theirs));
    }

    [Theory]
    [InlineData("GET", "/api/v1/calendars")]
    [InlineData("GET", "/api/v1/calendar/items?from=2027-06-01T00:00:00Z&to=2027-06-02T00:00:00Z")]
    [InlineData("GET", "/api/v1/calendar/events/01a2a0a2-e023-75e1-86fd-11d908fcae21")]
    public async Task The_calendar_needs_a_signed_in_user(string method, string path)
    {
        using var anonymous = _factory.CreateTestClient();

        var response = await anonymous.SendAsync(new HttpMethod(method), path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
