using RestaurantSaaS.Domain.Common;

namespace RestaurantSaaS.Domain.Entities;

/// <summary>NumberSequence: the counter of one document type in one branch. The format is fixed in code (DocumentKinds).</summary>
public sealed class NumberSequence : BranchEntity
{
    public string DocumentType { get; set; } = string.Empty;
    public long CurrentValue { get; set; }
}
