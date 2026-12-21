using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Nexus.Domain.Ownership;

namespace Nexus.Api.Tests.Support;

/// <summary>
/// The test-only owned entity. It lives in the test project only: the production model, migrations
/// and routes contain nothing for it. The test fixture adds it to the model and creates its table in the test database.
/// </summary>
public sealed class TestNote : IOwnedByUser
{
    public Guid Id { get; set; }

    public Guid OwnerId { get; set; }

    public string Text { get; set; } = string.Empty;
}

/// <summary>Adds <see cref="TestNote"/> to the model before the context's own configuration runs, which applies the ownership conventions.</summary>
#pragma warning disable EF1001 // ModelCustomizer is the supported base for replacing IModelCustomizer.
internal sealed class TestModelCustomizer(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        modelBuilder.Entity<TestNote>(entity =>
        {
            entity.ToTable("TestNotes");
            entity.HasKey(note => note.Id);
            entity.Property(note => note.Text).HasMaxLength(200).IsRequired();
        });

        base.Customize(modelBuilder, context);
    }
}
#pragma warning restore EF1001
