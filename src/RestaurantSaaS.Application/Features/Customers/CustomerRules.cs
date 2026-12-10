using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Domain.Entities;

namespace RestaurantSaaS.Application.Features.Customers;

/// <summary>Codes made by the system look like CUS-000001.</summary>
internal static class CustomerCodes
{
    public const string Prefix = "CUS-";

    public static string Format(int number) => $"{Prefix}{number:D6}";

    public static async Task<int> NextNumberAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var codes = await db.Set<Customer>().AsNoTracking()
            .Where(c => c.Code.StartsWith(Prefix))
            .Select(c => c.Code)
            .ToListAsync(ct);

        var max = 0;

        foreach (var code in codes)
        {
            if (int.TryParse(code.AsSpan(Prefix.Length), out var number) && number > max)
            {
                max = number;
            }
        }

        return max + 1;
    }
}

/// <summary>Small shared rules of the Customers module.</summary>
internal static class CustomerRules
{
    public const int MaxAddresses = 10;

    /// <summary>A phone search needs at least this many digits; a name search at least <see cref="MinNameLength"/> letters.</summary>
    public const int MinPhoneDigits = 3;

    public const int MinNameLength = 2;

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// True when the text looks like part of a phone number (digits, spaces, dashes, a leading plus) with enough digits.
    /// <paramref name="digits"/> then holds the digits without leading zeros, so "0300 123" finds "+92300123...".
    /// </summary>
    public static bool IsPhoneSearch(string term, out string digits)
    {
        digits = string.Empty;

        if (term.Any(ch => !(char.IsAsciiDigit(ch) || ch is ' ' or '-' or '+' or '(' or ')')))
        {
            return false;
        }

        var all = new string(term.Where(char.IsAsciiDigit).ToArray());

        if (all.Length < MinPhoneDigits)
        {
            return false;
        }

        digits = all.TrimStart('0');
        return digits.Length > 0;
    }

    /// <summary>Filters customers by a typed term: part of a phone number, or part of the name, code or email.</summary>
    public static IQueryable<Customer> ApplySearch(IQueryable<Customer> query, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return query;
        }

        var term = search.Trim();

        if (IsPhoneSearch(term, out var digits))
        {
            return query.Where(c =>
                c.Phone.Contains(digits)
                || (c.Phone2 != null && c.Phone2.Contains(digits))
                || c.Code.Contains(term));
        }

        return query.Where(c =>
            c.Name.Contains(term)
            || c.Code.Contains(term)
            || (c.Email != null && c.Email.Contains(term)));
    }
}
