using Microsoft.EntityFrameworkCore;
using Nexus.Application.Common;
using Nexus.Application.Notes;
using Nexus.Application.Ownership;
using Nexus.Application.Projects;
using Nexus.Application.Tasks;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Projects;

/// <summary>
/// The current user's projects. Every query names the owner as well as relying on the query filter. Tasks are only
/// read here, to count and calculate; they and their keys are changed through the Tasks module's interfaces, and notes
/// through the Notes module's.
/// </summary>
public sealed class ProjectService(
    NexusDbContext db, ICurrentUser currentUser, TimeProvider time, ITaskService tasks, ITaskKeys keys, INoteService notes)
    : IProjectService
{
    private const int Attempts = 3;

    public async Task<ServiceResult<PagedResult<ProjectModel>>> ListAsync(
        ProjectListQuery query, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        query.Page.Validate(errors);
        var search = TextRules.CheckSearch(errors, query.Search);
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<ProjectModel>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var projects = db.Projects.AsNoTracking().Where(p => p.OwnerId == ownerId);

        projects = query.Status switch
        {
            ProjectStatusFilter.Active => projects.Where(p => p.Status == ProjectStatus.Active),
            ProjectStatusFilter.Archived => projects.Where(p => p.Status == ProjectStatus.Archived),
            _ => projects,
        };

        if (search is not null)
        {
            var pattern = LikePattern.Contains(search);
            projects = projects.Where(p => EF.Functions.ILike(p.Name, pattern, LikePattern.Escape));
        }

        var totalCount = await projects.CountAsync(cancellationToken);
        var ascending = query.Direction == SortDirection.Ascending;
        var ordered = query.Sort switch
        {
            ProjectSortField.Created => ascending ? projects.OrderBy(p => p.CreatedUtc) : projects.OrderByDescending(p => p.CreatedUtc),
            ProjectSortField.Updated => ascending ? projects.OrderBy(p => p.UpdatedUtc) : projects.OrderByDescending(p => p.UpdatedUtc),
            _ => ascending ? projects.OrderBy(p => p.Name) : projects.OrderByDescending(p => p.Name),
        };

        var rows = await WithDetails(ordered.ThenBy(p => p.Id).Skip(query.Page.Skip).Take(query.Page.PageSize))
            .ToListAsync(cancellationToken);
        var counts = await CountsAsync(ownerId, [.. rows.Select(r => r.Project.Id)], cancellationToken);
        var items = rows.Select(r => ToModel(r, counts, kpis: null)).ToList();

        return new ServiceResult<PagedResult<ProjectModel>>.Ok(
            new PagedResult<ProjectModel>(items, query.Page.Page, query.Page.PageSize, totalCount));
    }

    public async Task<ServiceResult<ProjectModel>> GetAsync(Guid id, DateOnly? today, CancellationToken cancellationToken)
    {
        if (today is { } given)
        {
            var errors = new ValidationErrors();
            TaskRules.CheckToday(errors, given, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
            if (errors.HasErrors)
            {
                return new ServiceResult<ProjectModel>.Invalid(errors.ToDictionary());
            }
        }

        var ownerId = currentUser.GetRequiredUserId();
        var row = await WithDetails(db.Projects.AsNoTracking().Where(p => p.OwnerId == ownerId && p.Id == id))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return new ServiceResult<ProjectModel>.NotFound();
        }

        var counts = await CountsAsync(ownerId, [id], cancellationToken);
        IReadOnlyList<KpiValue>? kpis = null;
        if (today is { } date)
        {
            var figures = await db.Tasks.AsNoTracking()
                .Where(t => t.OwnerId == ownerId && t.ProjectId == id)
                .Select(t => new KpiTask(t.Status, t.Priority, t.DueDate))
                .ToListAsync(cancellationToken);
            kpis = ProjectKpis.Calculate(figures, date);
        }

        return new ServiceResult<ProjectModel>.Ok(ToModel(row, counts, kpis));
    }

    public async Task<ServiceResult<ProjectModel>> CreateAsync(
        CreateProjectCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (name, description, chosen) = ProjectRules.Validate(
            errors, command.Name, command.Description, command.KeyPrefix, command.TargetDate);
        if (errors.HasErrors)
        {
            return new ServiceResult<ProjectModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (chosen is not null && await keys.IsTakenAsync(chosen, cancellationToken))
        {
            return await PrefixUsedAsync(name, cancellationToken);
        }

        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            Guid created;
            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                var prefix = chosen ?? await SuggestKeyPrefixAsync(name, cancellationToken);
                try
                {
                    await keys.ReserveAsync(prefix, cancellationToken);
                    var project = Project.Create(ownerId, name, description, prefix, time.GetStorableUtcNow(), command.TargetDate);
                    db.Projects.Add(project);
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    created = project.Id;
                }
                catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
                {
                    // Someone else claimed the prefix meanwhile.
                    db.ChangeTracker.Clear();
                    if (chosen is null)
                    {
                        continue;
                    }

                    await transaction.RollbackAsync(cancellationToken);
                    return await PrefixUsedAsync(name, cancellationToken);
                }
            }

            return await GetAsync(created, today: null, cancellationToken);
        }

        return new ServiceResult<ProjectModel>.Conflict();
    }

    public async Task<ServiceResult<ProjectModel>> UpdateAsync(
        Guid id, UpdateProjectCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (name, description, chosen) = ProjectRules.Validate(
            errors, command.Name, command.Description, command.KeyPrefix, command.TargetDate);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<ProjectModel>.Invalid(errors.ToDictionary());
        }

        var project = await LoadAsync(id, cancellationToken);
        if (project is null)
        {
            return new ServiceResult<ProjectModel>.NotFound();
        }

        // Compared here so that a stale request is refused even when it would change nothing, and set as the expected
        // value so that a change made between this check and the save is refused by the database.
        var entry = db.Entry(project);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<ProjectModel>.Conflict();
        }

        var previous = project.KeyPrefix;
        var prefix = chosen ?? previous;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            if (prefix != previous)
            {
                if (await keys.HasIssuedAsync(previous, cancellationToken))
                {
                    return Invalid("keyPrefix", ProjectRules.PrefixLockedMessage);
                }

                if (await keys.IsTakenAsync(prefix, cancellationToken))
                {
                    return await PrefixUsedAsync(name, cancellationToken);
                }
            }

            try
            {
                if (prefix != previous)
                {
                    await keys.ReserveAsync(prefix, cancellationToken);
                }

                ConcurrencyToken.SetExpected(entry, version);
                project.Update(name, description, prefix, time.GetStorableUtcNow(), command.TargetDate);
                await db.SaveChangesAsync(cancellationToken);
                if (prefix != previous)
                {
                    await keys.ReleaseUnusedAsync(previous, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new ServiceResult<ProjectModel>.Conflict();
            }
            catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
            {
                return Invalid("keyPrefix", "That prefix is already used. Choose another.");
            }
        }

        return await GetAsync(id, today: null, cancellationToken);
    }

    public async Task<ServiceResult<ProjectModel>> SetTargetDateAsync(
        Guid id, DateOnly? targetDate, string? version, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        ProjectRules.ValidateTargetDate(errors, targetDate);
        var expected = TextRules.RequireVersion(errors, version);
        if (errors.HasErrors)
        {
            return new ServiceResult<ProjectModel>.Invalid(errors.ToDictionary());
        }

        var project = await LoadAsync(id, cancellationToken);
        if (project is null)
        {
            return new ServiceResult<ProjectModel>.NotFound();
        }

        var entry = db.Entry(project);
        if (ConcurrencyToken.Read(entry) != expected)
        {
            return new ServiceResult<ProjectModel>.Conflict();
        }

        ConcurrencyToken.SetExpected(entry, expected);
        project.Update(project.Name, project.Description, project.KeyPrefix, time.GetStorableUtcNow(), targetDate);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<ProjectModel>.Conflict();
        }

        return await GetAsync(id, today: null, cancellationToken);
    }

    public Task<ServiceResult<ProjectModel>> ArchiveAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStateAsync(id, project => project.Archive(time.GetStorableUtcNow()), cancellationToken);

    public Task<ServiceResult<ProjectModel>> UnarchiveAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStateAsync(id, project => project.Unarchive(time.GetStorableUtcNow()), cancellationToken);

    public async Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();

        // The Tasks and Notes modules clear their own references, on the same context and so in the same transaction.
        // Leaving this method without committing rolls every step back. The project's key prefix stays claimed for ever.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        int deleted;
        try
        {
            await tasks.UnlinkFromProjectAsync(id, cancellationToken);
            await notes.ClearProjectAssociationsAsync(id, cancellationToken);
            deleted = await db.Projects
                .Where(p => p.OwnerId == ownerId && p.Id == id)
                .ExecuteDeleteAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A task was saved while it was being unlinked.
            return new ServiceResult.Conflict();
        }
        catch (Exception exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            // A task, note or folder was linked to the project after the unlink.
            return new ServiceResult.Conflict();
        }

        if (deleted == 0)
        {
            return new ServiceResult.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult.Ok();
    }

    public async Task<string> SuggestKeyPrefixAsync(string? name, CancellationToken cancellationToken)
    {
        foreach (var candidate in KeyPrefixSuggestion.Candidates(name))
        {
            if (!await keys.IsTakenAsync(candidate, cancellationToken))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("No free key prefix could be found.");
    }

    private async Task<ServiceResult<ProjectModel>> PrefixUsedAsync(string name, CancellationToken cancellationToken)
    {
        var suggestion = await SuggestKeyPrefixAsync(name, cancellationToken);
        return Invalid("keyPrefix", $"That prefix is already used. Choose another, for example {suggestion}.");
    }

    private static ServiceResult<ProjectModel> Invalid(string field, string message)
    {
        var errors = new ValidationErrors();
        errors.Add(field, message);
        return new ServiceResult<ProjectModel>.Invalid(errors.ToDictionary());
    }

    private async Task<ServiceResult<ProjectModel>> ChangeStateAsync(
        Guid id, Func<Project, bool> change, CancellationToken cancellationToken)
    {
        var outcome = await ConcurrentChange.ApplyAsync(db, token => LoadAsync(id, token), change, cancellationToken);
        return outcome switch
        {
            ChangeOutcome.Done => await GetAsync(id, today: null, cancellationToken),
            ChangeOutcome.NotFound => new ServiceResult<ProjectModel>.NotFound(),
            _ => new ServiceResult<ProjectModel>.Conflict(),
        };
    }

    private Task<Project?> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.Projects.SingleOrDefaultAsync(p => p.OwnerId == ownerId && p.Id == id, cancellationToken);
    }

    // Whether the prefix is locked comes in the same query as the project.
    private IQueryable<ProjectRow> WithDetails(IQueryable<Project> projects) =>
        projects.Select(p => new ProjectRow(
            p,
            EF.Property<uint>(p, ConcurrencyToken.ColumnName),
            db.Set<TaskKeySpace>().AsNoTracking()
                .Any(s => s.OwnerId == p.OwnerId && s.Prefix == p.KeyPrefix && s.LastNumber > 0)));

    /// <summary>One grouped query for all the projects on a page, so the number of queries does not grow with them.</summary>
    private async Task<Dictionary<Guid, TaskStatusCounts>> CountsAsync(
        Guid ownerId, List<Guid> projectIds, CancellationToken cancellationToken)
    {
        if (projectIds.Count == 0)
        {
            return [];
        }

        var counts = await db.Tasks
            .AsNoTracking()
            .Where(t => t.OwnerId == ownerId && t.ProjectId != null && projectIds.Contains(t.ProjectId.Value))
            .GroupBy(t => new { ProjectId = t.ProjectId!.Value, t.Status })
            .Select(g => new { g.Key.ProjectId, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return counts.GroupBy(c => c.ProjectId).ToDictionary(
            group => group.Key,
            group =>
            {
                int Of(TaskItemStatus status) => group.Where(c => c.Status == status).Sum(c => c.Count);
                return new TaskStatusCounts(
                    Of(TaskItemStatus.ToDo), Of(TaskItemStatus.InProgress), Of(TaskItemStatus.Blocked),
                    Of(TaskItemStatus.Done), Of(TaskItemStatus.Cancelled));
            });
    }

    private static ProjectModel ToModel(
        ProjectRow row, Dictionary<Guid, TaskStatusCounts> counts, IReadOnlyList<KpiValue>? kpis)
    {
        var status = counts.GetValueOrDefault(row.Project.Id, TaskStatusCounts.Empty);
        return new ProjectModel(
            row.Project.Id,
            row.Project.Name,
            row.Project.Description,
            row.Project.Status,
            row.Project.KeyPrefix,
            row.KeyPrefixLocked,
            row.Project.TargetDate,
            row.Project.CreatedUtc,
            row.Project.UpdatedUtc,
            row.Project.ArchivedUtc,
            ConcurrencyToken.Format(row.Version),
            new ProjectProgress(status.ToDo + status.InProgress + status.Blocked + status.Done, status.Done),
            status,
            kpis);
    }

    private sealed record ProjectRow(Project Project, uint Version, bool KeyPrefixLocked);
}
