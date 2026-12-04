# M06 Menu Management

Status: written, **not yet built or run by the assistant** (no .NET SDK was available). The owner builds in Visual Studio and sends the errors.

## What is in this module

| Requirement | What was built |
|---|---|
| FR-M06-01 Categories and items | Categories (one level of sub-categories), items with code, name, Urdu name, kitchen name, description, type, price, cost, tax, station, tile colour, picture |
| FR-M06-02 Variants | Sizes per item (Small, Medium, Large...); one default size sets the item price |
| FR-M06-03 Modifiers | Modifier groups with choices, compulsory or optional, least and most choices, one group used by many items |
| FR-M06-04 Kitchen name, tile colour | Kitchen name (and Urdu) on the item, colour on category and item |
| FR-M06-05 On/off | Item on/off and category on/off; the POS view hides what is off |
| Price history | Every price change of an item or a size is written with who, when and an optional reason |
| Done-when check | "Create sample menu" (60 items) and a POS view that lists only what the POS will show |

## Screens (`Shared.UI/Pages/Menu`)

`/menu/items` (list, search, category and status filter, sort, paging), `/menu/items/new` and `/menu/items/{id}` (editor, picture, price history), `/menu/categories`, `/menu/modifiers`, `/menu/stations`, `/menu/pos-preview`. The "Menu" entry in `NavMenu` opens `/menu/items`. Permissions: `Menu.View` to see, `Menu.Manage` to change (both already existed).

## Code map

- Contracts: `Dtos/MenuDtos.cs`, `Services/IMenuService.cs`
- Application: `Features/Menu/*` (use cases), `Services/LocalMenuService.cs`
- Web: `Endpoints/Modules/MenuEndpoints.cs` (`/api/v1/menu/...`)
- Shared.UI: `Services/Remote/RemoteMenuService.cs`, `Pages/Menu/*`, `Components/MenuTabs.razor`
- Onboarding: the `menu` step is now automatic (ticks when the first item is saved or the sample menu is created).

## Schema change: one migration is needed

`MenuItem.ImageUrl` lost its 500-character limit (`MenuConfigurations.cs`), because the picture is stored in the row as a data URI (PNG or JPEG, about 100 KB). Create the migration for **both** databases, or (until the first client is live) delete the migration, drop the databases and create `Initial` again. Until then the app may refuse to start because the model and the database differ.

## Assumptions (confirmed with the owner unless marked)

1. **Picture:** stored in `MenuItem.ImageUrl` as a data URI, 100 KB at most. List queries never load it; it is read with its own call. Categories have a colour only, no picture.
2. **Station:** `Station` belongs to a branch but `MenuItem` belongs to the business. An item points to one station. With several branches the station of one branch is chosen; routing by branch comes with M10 and M16. Stations here have a name, Urdu name and order only (printer and KDS later). *(Default chosen; not answered by the owner.)*
3. **Item code:** a blank code is made by the system (`ITM-000001`), otherwise it is unique per business.
4. **Price:** with sizes, the item price is the price of the default size (only one default). History rows: a change of an item price (only while it has no sizes) and a change of a size price. A new item has no history. Adding or removing sizes writes no history row for the item itself.
5. **On/off:** `IsActive` is the manager's switch; `IsAvailable` is the kitchen's "out of stock" (M14) and is only read here. The POS shows an item when it is active, available, allowed on the POS and its category (and parent category) is on. Items are not deleted, only switched off. Empty categories, sizes, modifiers, empty modifier groups and unused stations can be deleted (soft delete).
6. **Tax:** the item stores `TaxRateId` and `PriceIncludesTax`; billing does not use them before M11. The editor lists taxes whose `AppliesTo` is `All` or fits the item type (Drink counts as Food).
7. **Categories:** two levels at most; names are unique inside the same parent.
8. **Modifier groups:** a compulsory group needs least choices of 1 or more; most choices is at least least choices; the number of choices is at least least choices; default choices do not exceed most choices. `RawMaterialId` of a modifier is not used before the inventory module.
9. **Sample menu:** 60 items, 9 categories, 4 modifier groups, with Urdu names; only while the business has no categories and no items. Prices are examples. No tax or station is set.
10. **Not in M06:** barcode, deals and combos, branch-wise prices, allergens, stock or recipe link, kitchen routing.

## Audit actions

`menu.category.created/updated/deleted`, `menu.station.created/updated/deleted`, `menu.item.created/updated/turned_on/turned_off/image_changed/image_removed`, `menu.modifier_group.created/updated/deleted`, `menu.sample_created`.

## For later modules

- **M09 POS** must read the menu through `GetPosMenuQuery` (`IMenuService.GetPosMenuAsync`). The picture is not part of it; add a query for pictures when the POS needs tiles with pictures.
- **M11 Billing:** item tax fields exist but `BillCalculator` does not use them yet.
- **M14 Kitchen:** setting `IsAvailable` to false hides an item from the POS view.

## Manual checks (owner)

1. Sign in as owner. Open **Menu**. On an empty menu press **Create sample menu**: 60 items appear. Search "tikka", "کڑاہی" and a code such as `ITM-000010`.
2. Filter by category "Pizza": 6 items; a pizza has three sizes and the "Pizza toppings" group.
3. Turn an item off on the list: the badge shows Off. Open **POS view**: the item is gone. Turn it on: it is back. Turn a category off: all its items leave the POS view.
4. Open an item, change a price, save: the **Price history** card shows the old and new price and your name. Change a size price: a row with the size name appears.
5. New item without a code: it gets the next `ITM-` number. A second item with the same name in the same category is refused.
6. Open **Modifiers**, make a compulsory group with least choices 0: it is refused (or set to 1). Try to delete a group an item uses: it is refused.
7. Add a picture (PNG or JPEG under 100 KB) to an item; a bigger file is refused. Remove it.
8. Open **Menu** as a Cashier: the lists are visible but there are no Edit, New or Turn off buttons.
9. After the migration: the onboarding step "Menu" shows as done after the first item is saved.
