using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;

namespace RestaurantSaaS.Application.Features.Licensing;

/// <summary>
/// Making license keys and freeing their PCs asks for the signed-in SuperAdmin's own password again, so an
/// unattended screen is not enough. It is checked against the password hash in the database.
/// </summary>
internal sealed class KeyPasswordGuard(IApplicationDbContext db, IPasswordHasher hasher, IClock clock)
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan BlockFor = TimeSpan.FromMinutes(15);

    private static readonly ConcurrentDictionary<Guid, (int Count, DateTime Since)> Failures = new();

    public async Task DemandAsync(Guid? userId, string? password, CancellationToken ct)
    {
        var id = userId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        if (Failures.TryGetValue(id, out var failed) && now - failed.Since >= BlockFor)
        {
            Failures.TryRemove(id, out _);
            failed = default;
        }

        if (failed.Count >= MaxAttempts)
        {
            throw new RequestRejectedException("key_password_blocked", "Too many wrong passwords. Try again in 15 minutes.");
        }

        var hash = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == id && u.IsActive && !u.IsDeleted)
            .Select(u => u.PasswordHash)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hash) || !hasher.Verify(password, hash))
        {
            Failures.AddOrUpdate(id, (1, now), (_, old) => (old.Count + 1, now));
            throw new RequestRejectedException("key_password_wrong", "The password is not correct.");
        }

        Failures.TryRemove(id, out _);
    }
}
