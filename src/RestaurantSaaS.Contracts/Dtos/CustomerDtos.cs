namespace RestaurantSaaS.Contracts.Dtos;

// M08 Customers. Phone numbers are kept in one international form (+923001234567).
// Balances, credit limit, loyalty and corporate fields belong to later modules and are not part of these DTOs.

/// <summary>A group of customers. DiscountPercent is stored now and applied by the order module later.</summary>
public sealed record CustomerGroupDto(Guid Id, string Name, decimal? DiscountPercent, bool CreditAllowed, int CustomerCount);

/// <summary>Id null creates a group. DiscountPercent is 0 to 100, or empty for none.</summary>
public sealed record SaveCustomerGroupRequest(Guid? Id, string Name, decimal? DiscountPercent, bool CreditAllowed);

/// <summary>One row of the customer list.</summary>
public sealed record CustomerListItemDto(
    Guid Id,
    string Code,
    string Name,
    string Phone,
    string? Phone2,
    Guid? GroupId,
    string? GroupName,
    bool IsBlocked,
    DateTime? LastOrderAt,
    int AddressCount);

public sealed record CustomerAddressDto(Guid Id, string Label, string AddressLine, string? Landmark, bool IsDefault);

/// <summary>Id null adds an address. Addresses missing from a save request are removed.</summary>
public sealed record SaveCustomerAddressRequest(Guid? Id, string Label, string AddressLine, string? Landmark, bool IsDefault);

/// <summary>One customer with the addresses.</summary>
public sealed record CustomerDto(
    Guid Id,
    string Code,
    string Name,
    string Phone,
    string? Phone2,
    string? Email,
    Guid? GroupId,
    string? GroupName,
    DateOnly? Birthday,
    string? Notes,
    bool IsBlocked,
    DateTime? LastOrderAt,
    IReadOnlyList<CustomerAddressDto> Addresses);

/// <summary>
/// Id null creates a customer (the code is made by the system). Phone is required and unique in the business.
/// The address list replaces the saved one: at most one default (the first marked one, or the first address).
/// </summary>
public sealed record SaveCustomerRequest(
    Guid? Id,
    string Name,
    string Phone,
    string? Phone2,
    string? Email,
    Guid? GroupId,
    DateOnly? Birthday,
    string? Notes,
    bool IsBlocked,
    IReadOnlyList<SaveCustomerAddressRequest> Addresses);

public sealed record SetCustomerBlockedRequest(bool IsBlocked);

/// <summary>A short result of a phone or name lookup, for the order screen. DefaultAddress is the line of the default address.</summary>
public sealed record CustomerLookupDto(
    Guid Id,
    string Code,
    string Name,
    string Phone,
    Guid? GroupId,
    string? GroupName,
    decimal? GroupDiscountPercent,
    bool IsBlocked,
    string? DefaultAddress);
