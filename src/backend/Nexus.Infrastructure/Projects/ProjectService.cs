using Microsoft.EntityFrameworkCore;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Projects;
using Nexus.Application.Tasks;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Projects;

/// <summary>
/// The current user's projects. Every query names the owner as well as relying on the query filter. Tasks are only
/// read here, to count progress; they are changed through <see cref="ITaskService"/>.
/// </summary>
public sealed class ProjectService(NexusDbContext db, ICurrentUser currentUser, TimeProvider time, ITaskService tasks)
    : IProjectService
{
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

        var rows = await ordered
            .ThenBy(p => p.Id)
            .Skip(query.Page.Skip)
            .Take(query.Page.PageSize)
            .Select(p => new ProjectRow(p, EF.Property<uint>(p, ConcurrencyToken.ColumnName)))
            .ToListAsync(cancellationToken);

        var progress = await ProgressAsync(ownerId, [.. rows.Select(r => r.Project.Id)], cancellationToken);
        var items = rows.Select(r => ToModel(r, progress)).ToList();

        return new ServiceResult<PagedResult<ProjectModel>>.Ok(
            new PagedResult<ProjectModel>(items, query.Page.Page, query.Page.PageSize, totalCount));
    }

    public async Task<ServiceResult<ProjectModel>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var row = await db.Projects
            .AsNoTracking()
            .Where(p => p.OwnerId == ownerId && p.Id == id)
            .Select(p => new ProjectRow(p, EF.Property<uint>(p, ConcurrencyToken.ColumnName)))
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return new ServiceResult<ProjectModel>.NotFound();
        }

        var progress = await ProgressAsync(ownerId, [id], cancellationToken);
        return new ServiceResult<ProjectModel>.Ok(ToModel(row, progress));
    }

    public async Task<ServiceResult<ProjectModel>> CreateAsync(
        CreateProjectCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (name, description) = ProjectRules.Validate(errors, command.Name, command.Description);
        if (errors.HasErrors)
        {
            return new ServiceResult<ProjectModel>.Invalid(errors.ToDictionary());
        }

        var project = Project.Create(currentUser.GetRequiredUserId(), name, description, time.GetStorableUtcNow());
        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);

        return await GetAsync(project.Id, cancellationToken);
    }

    public async Task<ServiceResult<ProjectModel>> UpdateAsync(
        Guid id, UpdateProjectCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (name, description) = ProjectRules.Validate(errors, command.Name, command.Description);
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

        ConcurrencyToken.SetExpected(entry, version);
        project.Update(name, description, time.GetStorableUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<ProjectModel>.Conflict();
        }

        return await GetAsync(id, cancellationToken);
    }

    public Task<ServiceResult<ProjectModel>> ArchiveAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStateAsync(id, project => project.Archive(time.GetStorableUtcNow()), cancellationToken);

    public Task<ServiceResult<ProjectModel>> UnarchiveAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStateAsync(id, project => project.Unarchive(time.GetStorableUtcNow()), cancellationToken);

    public async Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();

        // The Tasks module unlinks its own records, on the same context and so in the same transaction. Leaving
        // this method without committing rolls both steps back.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await tasks.UnlinkFromProjectAsync(id, cancellationToken);

        int deleted;
        try
        {
            deleted = await db.Projects
                .Where(p => p.OwnerId == ownerId && p.Id == id)
                .ExecuteDeleteAsync(cancellationToken);
        }
        catch (Exception exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            // A task was linked to the project after the unlink.
            return new ServiceResult.Conflict();
        }

        if (deleted == 0)
        {
            return new ServiceResult.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult.Ok();
    }

    private async Task<ServiceResult<ProjectModel>> ChangeStateAsync(
        Guid id, Func<Project, bool> change, CancellationToken cancellationToken)
    {
        var outcome = await ConcurrentChange.ApplyAsync(db, token => LoadAsync(id, token), change, cancellationToken);
        return outcome switch
        {
            ChangeOutcome.Done => await GetAsync(id, cancellationToken),
            ChangeOutcome.NotFound => new ServiceResult<ProjectModel>.NotFound(),
            _ => new ServiceResult<ProjectModel>.Conflict(),
        };
    }

    private Task<Project?> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.Projects.SingleOrDefaultAsync(p => p.OwnerId == ownerId && p.Id == id, cancellationToken);
    }

    /// <summary>One grouped query for all the projects on a page, so the number of queries does not grow with them.</summary>
    private async Task<Dictionary<Guid, ProjectProgress>> ProgressAsync(
        Guid ownerId, List<Guid> projectIds, CancellationToken cancellationToken)
    {
        if (projectIds.Count == 0)
        {
            return [];
        }

        var counts = await db.Tasks
            .AsNoTracking()
            .Where(t => t.OwnerId == ownerId && t.ProjectId != null && projectIds.Contains(t.ProjectId.Value))
            .GroupBy(t => t.ProjectId!.Value)
            .Select(g => new
            {
                ProjectId = g.Key,
                Total = g.Count(),
                Completed = g.Count(t => t.Status == TaskItemStatus.Completed),
            })
            .ToListAsync(cancellationToken);

        return counts.ToDictionary(c => c.ProjectId, c => new ProjectProgress(c.Total, c.Completed));
    }

    private static ProjectModel ToModel(ProjectRow row, Dictionary<Guid, ProjectProgress> progress) =>
        new(
            row.Project.Id,
            row.Project.Name,
            row.Project.Description,
            row.Project.Status,
            row.Project.CreatedUtc,
            row.Project.UpdatedUtc,
            row.Project.ArchivedUtc,
            ConcurrencyToken.Format(row.Version),
            progress.GetValueOrDefault(row.Project.Id, ProjectProgress.Empty));

    private sealed record ProjectRow(Project Project, uint Version);
}
