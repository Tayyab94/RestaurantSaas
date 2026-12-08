# M07 Tables

Status: **written, not yet built or tested.** Build first and fix compile errors.
**No schema change, so no migration.** `Floor` and `RestaurantTable` already exist in the database.

## Screens

| Screen | Route | Permission | FR |
|---|---|---|---|
| Floor map (tiles by floor, colours, legend, refresh every 15 seconds) | `/tables` | Table.View | FR-M07-02, FR-M07-03 |
| Floors and tables (add, edit, delete, add many) | `/tables/manage` | Table.Manage | FR-M07-01 |
| Onboarding step "Tables and floors" | dashboard checklist | | ticks when the first table is saved |

Endpoints are under `/api/v1/tables/...` (see `TableEndpoints.cs`). Waiter and Cashier have Table.View only; Owner and Manager have Table.Manage.

## Status colours (UI/UX Section 7)

Free green, Occupied orange, Reserved blue, Billing purple. The status word is always printed on the tile as well.

## Rules

* A floor name is unique inside a branch. A floor can only be deleted when it has no tables; it can be switched off instead (hidden from the map).
* A table number is unique inside a branch (the database index already enforces it). Seats 1 to 100. Shape: Square, Round or Rectangle.
* The branch of a saved floor or table cannot be changed. A table can move to another floor of the same branch.
* **Free and Reserved are set by hand** (Table.Manage). **Occupied and Billing come from orders.** A table that has an open order (`CurrentOrderId`) cannot be changed by hand.
* A table is deleted (soft delete) only when it is Free and has no open order.
* "Add many tables": prefix, first number, count (1 to 100), seats, shape. Numbers that already exist are skipped and counted.
* Test buttons ("Test: Occupied", "Test: Billing") on the floor map exist only to check the colours before M09 exists. They set the status without an order and are written to the audit log as `tables.status.test`. Remove or hide them when M09 is done.
* The map shows guests and elapsed time from the open order (`Order.GuestCount`, `Order.OpenedAt`).
* Floor map uses a tile grid per floor. `PosX`, `PosY` are not used yet.

## For the next modules

* **M09 Orders / M11 Billing** change the table status only through `TableStatusService`:
  * `OccupyAsync(tableId, orderId)` when an order is opened on a table (also sets `CurrentOrderId`).
  * `BillingAsync(tableId, orderId)` when the bill is asked for.
  * `ReleaseAsync(tableId, orderId)` when the order is paid or cancelled (Free, `CurrentOrderId` cleared).
  * It changes the rows but does not save; save it together with the order.
* **M16** (transfer and merge) uses `MergedIntoTableId`. **M40** (reservations, QR) uses `QrToken` and `Reservation`. Neither is touched here.

## Audit actions

`tables.floor.created/updated/deleted`, `tables.table.created/updated/deleted/bulk_created`, `tables.status.changed`, `tables.status.test`.

## Manual checks (after the first successful build, signed in as Owner)

1. Open **Tables**. With no floors the map says "No floors yet". Open **Floors and tables**.
2. Add a floor "Ground floor". Add the same name again: refused. Add "First floor".
3. **Add many tables**: floor Ground floor, prefix T, from 1, count 10, seats 4. Ten tables appear. Run it again: "0 tables were added. 10 already existed".
4. **New table** T11 with seats 6, shape Round, on First floor. A repeated number is refused. Seats 0 is refused.
5. The dashboard step "Tables and floors" is ticked.
6. Open **Tables**. Floor tabs show the counts; tiles are green with the word Free. Round and Rectangle shapes look different.
7. Tap T1, press **Reserve**: blue, Reserved. **Mark free**: green again.
8. Tap T2, **Test: Occupied**: orange. **Test: Billing**: purple. **Mark free** returns it. The legend counts change each time.
9. Try deleting a floor with tables: refused. Switch the floor off: it leaves the map. Delete T3 (Free): works. Delete T2 while Test: Occupied: refused.
10. Sign in as a Waiter: the map is visible but there are no Reserve, Mark free or Test buttons and no "Floors and tables" tab. Opening `/tables/manage` by address is refused.
11. Leave the map open on one device and change a table on another: the colour changes within 15 seconds.
12. The audit log shows the actions listed above.
