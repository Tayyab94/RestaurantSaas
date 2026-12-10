# M08 Customers

Status: **written, not yet built or tested.** Build first and fix compile errors.
**No schema change, so no migration.** `Customer`, `CustomerGroup` and `CustomerAddress` already exist in the database.

## Screens

| Screen | Route | Permission | FR |
|---|---|---|---|
| Customer list (search while typing, group and status filters, sort, paging, block/unblock) | `/customers` | Customer.View (block needs Customer.Manage) | FR-M08-01, FR-M08-02 |
| Customer editor (details and addresses, delete) | `/customers/new`, `/customers/{id}` | Customer.View to open, Customer.Manage to save | FR-M08-01 |
| Customer groups (name, discount %, credit allowed) | `/customers/groups` | Customer.View, Customer.Manage to change | FR-M08-03 |

Endpoints are under `/api/v1/customers/...` (see `CustomerEndpoints.cs`). The NavMenu item "Customers" now opens `/customers`.

## Permissions

New: `Customer.View` and `Customer.Manage`. Owner gets them at start-up. In `SystemRoles` (new businesses): Manager and Cashier get both, Waiter gets View, Kitchen gets none.
**Existing businesses:** Manager, Cashier and Waiter keep their old permissions. Give them the new ones in Roles.

## Rules (assumptions are marked A)

* **Phone is required and unique** in the business (database index on `TenantId, Phone`). The second phone is optional. A number cannot belong to two customers, whether it is saved as first or second number. (A)
* **Phone format:** the existing `PhoneNumber.TryNormalize` is used. `0300 1234567`, `0300-1234567` and `+92 300 1234567` are all saved as `+923001234567`. The country code is the same default (92) as in registration. (A)
* **Code** is made by the system: `CUS-000001`. It cannot be edited.
* **Search** (list and lookup): text made of digits, spaces, dashes and a plus with at least 3 digits is a phone search. It matches any part of the first or second phone (leading zeros ignored, so `0300123` finds `+92300123...`) or the code. Other text matches name, code or email. The list searches while typing (2 letters or 3 digits). (A)
* **Lookup** (`LookupCustomersQuery`, `ICustomerService.LookupAsync`): for the order screen in M09. Needs 3 digits or 2 letters, returns at most 20 customers with group, group discount and the default address line.
* **Addresses:** label, address, landmark, one default. The save request replaces the saved list: known ids are updated, new ones added, missing ones removed. At most 10. The first marked default stays default; if none is marked the first address is. `AreaId`, latitude and longitude stay empty until M18 (Delivery areas). (A)
* **Groups:** name unique, discount 0 to 100 (0 is saved as none), credit allowed flag. A group with customers cannot be deleted. The discount is only stored here; M09 or M28 applies it. (A)
* **Block:** a blocked customer stays in the list. M09 must refuse to attach a blocked customer to a new order.
* **Delete (soft):** only when the customer has no orders, no balance, no advance, no points and no last order date. Otherwise block the customer. (A)
* Not in M08: credit limit, ledger, advance (M21), corporate fields and price list (M28), loyalty (M41), order history (needs M09), merge duplicates.
* Every create, change, block and delete writes an audit line (`customers.customer.*`, `customers.group.*`).

## Manual checks

1. Build. Start the app. Sign in as Owner. The menu shows Customers and opens `/customers` (empty state).
2. Add a group "Regular" with 10 percent. Add a second group, then delete it.
3. New customer: name, phone `0300-1234567`, group, birthday, two addresses (set the second as default). Save. The page reopens as `/customers/{id}`, the code is `CUS-000001`, the phone shows `+923001234567`.
4. Add another customer with phone `+92 300 1234567`. It must say the number already belongs to the first customer.
5. In the list type `300123`. The customer appears while typing. Type `0300 1234`, then the name in small letters.
6. Edit the customer: remove one address, change the default, save, reopen. Check both.
7. Block and unblock from the list. Try to delete a group that has a customer (rejected). Delete a customer without orders (works).
8. Sign in as a Waiter (after giving Customer.View): list opens, editor is read-only, no New button, no Block.
9. Audit log shows the customer lines.
