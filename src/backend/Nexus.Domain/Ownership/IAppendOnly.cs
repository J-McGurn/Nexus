namespace Nexus.Domain.Ownership;

/// <summary>
/// Marks a record that is written once. Persistence refuses to change or delete one. It is removed only by the
/// database, together with the record it belongs to.
/// </summary>
public interface IAppendOnly;
