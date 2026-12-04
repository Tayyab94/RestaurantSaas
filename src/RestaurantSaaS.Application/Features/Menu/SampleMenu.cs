using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Onboarding;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Menu;

// Done-when check of M06: a sample menu of 60 items (9 categories, 4 modifier groups) so the owner can try
// search, variants, modifiers and on/off at once. It runs only while the business has no categories and no items.
// Prices are examples only. Tax and kitchen station are not set; the owner sets them in the item editor.

[RequirePermission(Permissions.MenuManage)]
public sealed record CreateSampleMenuCommand : IRequest<SampleMenuResultDto>;

internal sealed class CreateSampleMenuHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit, IClock clock)
    : IRequestHandler<CreateSampleMenuCommand, SampleMenuResultDto>
{
    private sealed record Choice(string Name, string? Urdu, decimal Price, bool IsDefault = false);

    private sealed record GroupSpec(string Name, int Min, int Max, bool Required, Choice[] Choices);

    private sealed record ItemSpec(string Name, string Urdu, decimal Price, (string Name, decimal Price)[]? Variants = null, string? Group = null);

    private sealed record CategorySpec(string Name, string Urdu, string Code, string Color, MenuItemItemType Type, ItemSpec[] Items);

    private static readonly GroupSpec[] Groups =
    [
        new("Spice level", 1, 1, true,
        [
            new("Mild", "ہلکا", 0),
            new("Medium", "درمیانہ", 0, true),
            new("Hot", "تیز", 0),
        ]),
        new("Pizza toppings", 0, 3, false,
        [
            new("Extra cheese", "اضافی پنیر", 150),
            new("Olives", "زیتون", 80),
            new("Jalapenos", "ہرمرچ", 60),
            new("Mushrooms", "کھمبی", 100),
        ]),
        new("Burger add-ons", 0, 3, false,
        [
            new("Extra patty", "اضافی پیٹی", 250),
            new("Cheese slice", "چیز سلائس", 50),
            new("Fried egg", "انڈا", 60),
            new("Fries", "فرائز", 120),
        ]),
        new("Sweetness", 1, 1, true,
        [
            new("Normal sugar", "عام چینی", 0, true),
            new("Less sugar", "کم چینی", 0),
            new("No sugar", "بغیر چینی", 0),
        ]),
    ];

    private static readonly CategorySpec[] Categories =
    [
        new("Starters", "شروعات", "STR", "#E67E22", MenuItemItemType.Food,
        [
            new("Chicken Samosa", "چکن سموسہ", 120),
            new("Vegetable Pakora", "سبزی پکوڑے", 150),
            new("Chicken Wings", "چکن ونگز", 480),
            new("French Fries", "فرنچ فرائز", 250),
            new("Chicken Nuggets", "چکن نگٹس", 390),
            new("Chicken Corn Soup", "چکن کارن سوپ", 260),
        ]),
        new("Karahi and Handi", "کڑاہی اور ہانڈی", "KRH", "#C0392B", MenuItemItemType.Food,
        [
            new("Chicken Karahi", "چکن کڑاہی", 1100, [("Half", 1100), ("Full", 2000)], "Spice level"),
            new("Mutton Karahi", "مٹن کڑاہی", 1900, [("Half", 1900), ("Full", 3600)], "Spice level"),
            new("Chicken Handi", "چکن ہانڈی", 1000, [("Half", 1000), ("Full", 1900)], "Spice level"),
            new("Beef Nihari", "بیف نہاری", 650),
            new("Daal Mash", "دال ماش", 420),
            new("Mixed Vegetable", "مکس سبزی", 450),
        ]),
        new("BBQ and Grill", "بار بی کیو", "BBQ", "#8E44AD", MenuItemItemType.Food,
        [
            new("Chicken Tikka", "چکن تکہ", 380, null, "Spice level"),
            new("Chicken Malai Boti", "ملائی بوٹی", 780, null, "Spice level"),
            new("Seekh Kabab", "سیخ کباب", 650, null, "Spice level"),
            new("Beef Bihari Boti", "بہاری بوٹی", 900, null, "Spice level"),
            new("Reshmi Kabab", "ریشمی کباب", 750, null, "Spice level"),
            new("Mutton Chops", "مٹن چاپ", 1600, null, "Spice level"),
            new("Fish Tikka", "فش تکہ", 1250, null, "Spice level"),
        ]),
        new("Rice and Biryani", "چاول اور بریانی", "RCE", "#D4AC0D", MenuItemItemType.Food,
        [
            new("Chicken Biryani", "چکن بریانی", 380),
            new("Beef Pulao", "بیف پلاؤ", 420),
            new("Egg Fried Rice", "ایگ فرائیڈ رائس", 360),
            new("Chicken Chowmein", "چکن چاؤمین", 480),
            new("Plain Rice", "سادہ چاول", 180),
        ]),
        new("Burgers and Sandwiches", "برگر اور سینڈوچ", "BGR", "#BA4A00", MenuItemItemType.Food,
        [
            new("Zinger Burger", "زنگر برگر", 450, [("Single", 450), ("Double", 750)], "Burger add-ons"),
            new("Beef Burger", "بیف برگر", 550, [("Single", 550), ("Double", 900)], "Burger add-ons"),
            new("Chicken Burger", "چکن برگر", 390, [("Single", 390), ("Double", 640)], "Burger add-ons"),
            new("Club Sandwich", "کلب سینڈوچ", 520, null, "Burger add-ons"),
            new("Grilled Chicken Sandwich", "گرلڈ چکن سینڈوچ", 480, null, "Burger add-ons"),
            new("Chicken Shawarma", "چکن شوارما", 280),
            new("Beef Wrap", "بیف ریپ", 420),
        ]),
        new("Pizza", "پیزا", "PZA", "#CB4335", MenuItemItemType.Food,
        [
            new("Fajita Pizza", "فاجیتا پیزا", 650, [("Small", 650), ("Medium", 1100), ("Large", 1500)], "Pizza toppings"),
            new("Tikka Pizza", "تکہ پیزا", 650, [("Small", 650), ("Medium", 1100), ("Large", 1500)], "Pizza toppings"),
            new("Cheese Lover Pizza", "چیز لَور پیزا", 600, [("Small", 600), ("Medium", 1000), ("Large", 1400)], "Pizza toppings"),
            new("Pepperoni Pizza", "پیپرونی پیزا", 750, [("Small", 750), ("Medium", 1250), ("Large", 1700)], "Pizza toppings"),
            new("Veggie Pizza", "ویجی پیزا", 550, [("Small", 550), ("Medium", 950), ("Large", 1300)], "Pizza toppings"),
            new("Garlic Bread", "گارلک بریڈ", 320),
        ]),
        new("Breads", "روٹیاں", "BRD", "#A04000", MenuItemItemType.Food,
        [
            new("Plain Naan", "سادہ نان", 40),
            new("Roghni Naan", "روغنی نان", 60),
            new("Tandoori Roti", "تندوری روٹی", 25),
            new("Garlic Naan", "لہسن نان", 90),
            new("Paratha", "پراٹھا", 70),
        ]),
        new("Drinks", "مشروبات", "DRK", "#2E86C1", MenuItemItemType.Drink,
        [
            new("Mineral Water", "منرل واٹر", 80),
            new("Soft Drink", "سافٹ ڈرنک", 120, [("Regular", 120), ("Large", 180)]),
            new("Fresh Lime", "لیموں پانی", 180, null, "Sweetness"),
            new("Mint Margarita", "منٹ مارگریٹا", 250),
            new("Sweet Lassi", "میٹھی لسی", 220, null, "Sweetness"),
            new("Doodh Patti Chai", "دودھ پتی چائے", 120, null, "Sweetness"),
            new("Kashmiri Chai", "کشمیری چائے", 220, null, "Sweetness"),
            new("Cold Coffee", "کولڈ کافی", 380, null, "Sweetness"),
            new("Mango Shake", "مینگو شیک", 350, null, "Sweetness"),
            new("Banana Shake", "بنانا شیک", 330, null, "Sweetness"),
        ]),
        new("Desserts", "میٹھا", "DST", "#D81B60", MenuItemItemType.Food,
        [
            new("Gulab Jamun", "گلاب جامن", 180),
            new("Kheer", "کھیر", 220),
            new("Gajar Halwa", "گاجر کا حلوہ", 280),
            new("Kulfi", "قلفی", 200),
            new("Brownie with Ice Cream", "براؤنی ود آئس کریم", 420),
            new("Ice Cream Scoop", "آئس کریم", 150),
            new("Rasmalai", "رس ملائی", 300),
            new("Chocolate Lava Cake", "چاکلیٹ لاوا کیک", 450),
        ]),
    ];

    public async Task<SampleMenuResultDto> HandleAsync(CreateSampleMenuCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "A menu belongs to a business.");

        if (await db.Set<MenuCategory>().AnyAsync(ct) || await db.Set<MenuItem>().AnyAsync(ct))
        {
            throw new RequestRejectedException("menu_not_empty", "The sample menu can only be added while the menu is empty.");
        }

        // Modifier groups. A name that already exists is reused (the groups are shared by all items).
        var existingGroups = await db.Set<ModifierGroup>().ToListAsync(ct);
        var groupIdByName = existingGroups.ToDictionary(g => g.Name, g => g.Id);
        var groupsAdded = 0;

        foreach (var spec in Groups)
        {
            if (groupIdByName.ContainsKey(spec.Name))
            {
                continue;
            }

            var group = new ModifierGroup { TenantId = tenantId, Name = spec.Name, MinSelect = spec.Min, MaxSelect = spec.Max, IsRequired = spec.Required };
            db.Set<ModifierGroup>().Add(group);
            groupIdByName[spec.Name] = group.Id;
            groupsAdded++;

            for (var index = 0; index < spec.Choices.Length; index++)
            {
                var choice = spec.Choices[index];

                db.Set<Modifier>().Add(new Modifier
                {
                    TenantId = tenantId,
                    ModifierGroupId = group.Id,
                    Name = choice.Name,
                    NameUrdu = choice.Urdu,
                    Price = choice.Price,
                    IsDefault = choice.IsDefault,
                    SortOrder = index + 1,
                });
            }
        }

        var number = await ItemCodes.NextNumberAsync(db, ct);
        var itemCount = 0;

        for (var categoryIndex = 0; categoryIndex < Categories.Length; categoryIndex++)
        {
            var spec = Categories[categoryIndex];

            var category = new MenuCategory
            {
                TenantId = tenantId,
                Name = spec.Name,
                NameUrdu = spec.Urdu,
                Code = spec.Code,
                ColorHex = spec.Color,
                SortOrder = categoryIndex + 1,
                IsActive = true,
            };

            db.Set<MenuCategory>().Add(category);

            for (var itemIndex = 0; itemIndex < spec.Items.Length; itemIndex++)
            {
                var row = spec.Items[itemIndex];

                var item = new MenuItem
                {
                    TenantId = tenantId,
                    CategoryId = category.Id,
                    Code = ItemCodes.Format(number++),
                    Name = row.Name,
                    NameUrdu = row.Urdu,
                    ItemType = spec.Type,
                    BasePrice = row.Price,
                    AllowDiscount = true,
                    IsActive = true,
                    IsAvailable = true,
                    ShowOnPos = true,
                    SortOrder = itemIndex + 1,
                };

                db.Set<MenuItem>().Add(item);
                itemCount++;

                if (row.Variants is { Length: > 0 } variants)
                {
                    for (var variantIndex = 0; variantIndex < variants.Length; variantIndex++)
                    {
                        db.Set<ItemVariant>().Add(new ItemVariant
                        {
                            TenantId = tenantId,
                            MenuItemId = item.Id,
                            Name = variants[variantIndex].Name,
                            Price = variants[variantIndex].Price,
                            IsDefault = variantIndex == 0,
                            SortOrder = variantIndex + 1,
                        });
                    }
                }

                if (row.Group is not null)
                {
                    db.Set<ItemModifierGroup>().Add(new ItemModifierGroup
                    {
                        TenantId = tenantId,
                        MenuItemId = item.Id,
                        ModifierGroupId = groupIdByName[row.Group],
                        SortOrder = 1,
                    });
                }
            }
        }

        await OnboardingTick.DoneAsync(db, tenantId, current.UserId, clock.UtcNow, OnboardingSteps.MenuKey, ct);

        audit.Add(
            "menu.sample_created",
            "Menu",
            tenantId,
            newValues: new { Categories = Categories.Length, Items = itemCount, ModifierGroups = groupsAdded });

        await db.SaveChangesAsync(ct);
        return new SampleMenuResultDto(Categories.Length, itemCount, groupsAdded);
    }
}
