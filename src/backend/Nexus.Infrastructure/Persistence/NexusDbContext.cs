using Microsoft.EntityFrameworkCore;

namespace Nexus.Infrastructure.Persistence;

public sealed class NexusDbContext(DbContextOptions<NexusDbContext> options) : DbContext(options);
