using Microsoft.EntityFrameworkCore;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tasks;

/// <summary>
/// The current user's tasks. Every query names the owner as well as relying on the query filter. Projects are only
/// read here: to check that a named project is the caller's, and to show its name.
/// </summary>
public sealed class TaskService(NexusDbContext db, ICurrentUser currentUser, TimeProvider time) : ITaskService
{
    public async Task<ServiceResult<PagedResult<TaskModel>>> ListAsync(
        TaskListQuery query, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var search = TaskRules.ValidateList(errors, query, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<TaskModel>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var tasks = Filter(db.Tasks.AsNoTracking().Where(t => t.OwnerId == ownerId), query, search);

        var totalCount = await tasks.CountAsync(cancellationToken);
        var rows = await WithDetails(Order(tasks, query.Sort, query.Direction).Skip(query.Page.Skip).Take(query.Page.PageSize))
            .ToListAsync(cancellationToken);

        return new ServiceResult<PagedResult<TaskModel>>.Ok(
            new PagedResult<TaskModel>([.. rows.Select(ToModel)], query.Page.Page, query.Page.PageSize, totalCount));
    }

    public async Task<ServiceResult<TaskModel>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var row = await WithDetails(db.Tasks.AsNoTracking().Where(t => t.OwnerId == ownerId && t.Id == id))
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? new ServiceResult<TaskModel>.NotFound()
            : new ServiceResult<TaskModel>.Ok(ToModel(row));
    }

    public async Task<ServiceResult<TaskModel>> CreateAsync(CreateTaskCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description) = TaskRules.Validate(errors, command.Title, command.Description, command.Priority, command.DueDate);
        if (errors.HasErrors)
        {
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        if (!await IsOwnProjectAsync(ownerId, command.ProjectId, cancellationToken))
        {
            return InvalidProject();
        }

        var task = TaskItem.Create(
            ownerId, command.ProjectId, title, description, command.Priority ?? TaskPriority.None, command.DueDate,
            time.GetStorableUtcNow());
        db.Tasks.Add(task);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            // The project was deleted after the check.
            return InvalidProject();
        }

        return await GetAsync(task.Id, cancellationToken);
    }

    public async Task<ServiceResult<TaskModel>> UpdateAsync(
        Guid id, UpdateTaskCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description) = TaskRules.Validate(errors, command.Title, command.Description, command.Priority, command.DueDate);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        var task = await LoadAsync(id, cancellationToken);
        if (task is null)
        {
            return new ServiceResult<TaskModel>.NotFound();
        }

        var entry = db.Entry(task);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<TaskModel>.Conflict();
        }

        if (!await IsOwnProjectAsync(currentUser.GetRequiredUserId(), command.ProjectId, cancellationToken))
        {
            return InvalidProject();
        }

        ConcurrencyToken.SetExpected(entry, version);
        task.Update(
            title, description, command.ProjectId, command.Priority ?? TaskPriority.None, command.DueDate,
            time.GetStorableUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<TaskModel>.Conflict();
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            return InvalidProject();
        }

        return await GetAsync(id, cancellationToken);
    }

    public Task<ServiceResult<TaskModel>> CompleteAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStateAsync(id, task => task.Complete(time.GetStorableUtcNow()), cancellationToken);

    public Task<ServiceResult<TaskModel>> ReopenAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStateAsync(id, task => task.Reopen(time.GetStorableUtcNow()), cancellationToken);

    public async Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var deleted = await db.Tasks
            .Where(t => t.OwnerId == ownerId && t.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 0 ? new ServiceResult.NotFound() : new ServiceResult.Ok();
    }

    public Task<int> UnlinkFromProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Tasks are unlinked from a project only inside the caller's transaction.");
        }

        var ownerId = currentUser.GetRequiredUserId();
        var now = time.GetStorableUtcNow();
        return db.Tasks
            .Where(t => t.OwnerId == ownerId && t.ProjectId == projectId)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(t => t.ProjectId, (Guid?)null)
                    .SetProperty(t => t.UpdatedUtc, now),
                cancellationToken);
    }

    private static IQueryable<TaskItem> Filter(IQueryable<TaskItem> tasks, TaskListQuery query, string? search)
    {
        tasks = query.Status switch
        {
            TaskStatusFilter.Open => tasks.Where(t => t.Status == TaskItemStatus.Open),
            TaskStatusFilter.Completed => tasks.Where(t => t.Status == TaskItemStatus.Completed),
            _ => tasks,
        };

        switch (query.Project)
        {
            case TaskProjectFilter.None:
                tasks = tasks.Where(t => t.ProjectId == null);
                break;
            case TaskProjectFilter.Specific specific:
                tasks = tasks.Where(t => t.ProjectId == specific.ProjectId);
                break;
        }

        if (query.Priority is TaskPriorityFilter.Only only)
        {
            tasks = tasks.Where(t => t.Priority == only.Priority);
        }

        // Today is present for every window that needs it: the rules refuse the request otherwise.
        var today = query.Today.GetValueOrDefault();
        tasks = query.Due switch
        {
            TaskDueWindow.Overdue => tasks.Where(t => t.Status == TaskItemStatus.Open && t.DueDate != null && t.DueDate < today),
            TaskDueWindow.Today => tasks.Where(t => t.DueDate == today),
            TaskDueWindow.Upcoming => tasks.Where(t => t.DueDate > today),
            TaskDueWindow.None => tasks.Where(t => t.DueDate == null),
            _ => tasks,
        };

        if (search is not null)
        {
            var pattern = LikePattern.Contains(search);
            tasks = tasks.Where(t => EF.Functions.ILike(t.Title, pattern, LikePattern.Escape));
        }

        return tasks;
    }

    // Every order ends with the identifier, so that pages do not overlap or skip rows when values are equal.
    private static IQueryable<TaskItem> Order(IQueryable<TaskItem> tasks, TaskSortField sort, SortDirection direction)
    {
        var ascending = direction == SortDirection.Ascending;
        var ordered = sort switch
        {
            TaskSortField.Title => ascending ? tasks.OrderBy(t => t.Title) : tasks.OrderByDescending(t => t.Title),

            // Tasks without a due date come last in both directions.
            TaskSortField.DueDate => ascending
                ? tasks.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate)
                : tasks.OrderBy(t => t.DueDate == null).ThenByDescending(t => t.DueDate),
            TaskSortField.Priority => ascending ? tasks.OrderBy(t => t.Priority) : tasks.OrderByDescending(t => t.Priority),
            _ => ascending ? tasks.OrderBy(t => t.CreatedUtc) : tasks.OrderByDescending(t => t.CreatedUtc),
        };

        return ordered.ThenBy(t => t.Id);
    }

    // The project's name comes in the same query, so a page of tasks costs one query however long it is.
    private IQueryable<TaskRow> WithDetails(IQueryable<TaskItem> tasks) =>
        tasks.Select(t => new TaskRow(
            t,
            EF.Property<uint>(t, ConcurrencyToken.ColumnName),
            db.Projects.AsNoTracking()
                .Where(p => p.Id == t.ProjectId && p.OwnerId == t.OwnerId)
                .Select(p => p.Name)
                .FirstOrDefault()));

    private Task<TaskItem?> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.Tasks.SingleOrDefaultAsync(t => t.OwnerId == ownerId && t.Id == id, cancellationToken);
    }

    private async Task<bool> IsOwnProjectAsync(Guid ownerId, Guid? projectId, CancellationToken cancellationToken) =>
        projectId is null
        || await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId && p.OwnerId == ownerId, cancellationToken);

    private async Task<ServiceResult<TaskModel>> ChangeStateAsync(
        Guid id, Func<TaskItem, bool> change, CancellationToken cancellationToken)
    {
        var outcome = await ConcurrentChange.ApplyAsync(db, token => LoadAsync(id, token), change, cancellationToken);
        return outcome switch
        {
            ChangeOutcome.Done => await GetAsync(id, cancellationToken),
            ChangeOutcome.NotFound => new ServiceResult<TaskModel>.NotFound(),
            _ => new ServiceResult<TaskModel>.Conflict(),
        };
    }

    // One message whether the project does not exist or is someone else's, so that nothing is revealed.
    private static ServiceResult<TaskModel> InvalidProject()
    {
        var errors = new ValidationErrors();
        errors.Add("projectId", TaskRules.InvalidProjectMessage);
        return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
    }

    private static TaskModel ToModel(TaskRow row) =>
        new(
            row.Task.Id,
            row.Task.Title,
            row.Task.Description,
            row.Task.Status,
            row.Task.Priority,
            row.Task.DueDate,
            row.Task.ProjectId,
            row.ProjectName,
            row.Task.CompletedUtc,
            row.Task.CreatedUtc,
            row.Task.UpdatedUtc,
            ConcurrencyToken.Format(row.Version));

    private sealed record TaskRow(TaskItem Task, uint Version, string? ProjectName);
}
