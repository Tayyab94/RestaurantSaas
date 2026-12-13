# M09 Order Taking

Status: **written, not yet built or tested.** Build first and fix compile errors.
**No schema change, so no migration.** `Order`, `OrderItem`, `OrderItemModifier`, `OrderTable`, `OrderDiscount`, `OrderStatusHistory`, `KitchenTicket`, `KitchenTicketItem`, `ReasonCode` and `ApprovalLog` already exist.

## Screens

| Screen | Route | Permission | FR |
|---|---|---|---|
| Open orders (search, status filter, refresh every 15 seconds) | `/orders` | Order.View | FR-M09-01 |
| Order-taking screen (menu grid, item sheet, order panel, discount, void, cancel) | `/orders/new?type=DineIn&tableId=...&branchId=...` and `/orders/new?type=Takeaway` | Order.View to look, Order.Create to change | FR-M09-01 to 09 |
| Order screen of an existing order | `/orders/{id}` | same | |
| Floor map buttons "New order" and "Open order" | `/tables` | Order.Create / Order.View | FR-M09-02 |

The "Orders" entry of `NavMenu` now opens `/orders`. "Bill and pay" is shown disabled until M11.

Endpoints are under `/api/v1/orders/...` (see `OrderEndpoints.cs`). Use cases are in `Application/Features/Orders`: `SaveOrder.cs`, `OrderActions.cs`, `OrderQueries.cs`, `OrderSupport.cs`.

## How one order works

1. The waiter taps a free table (or New takeaway). The screen keeps the cart in memory; nothing is saved yet.
2. **Save** (or Send, Hold, Discount, which save first) calls `SaveOrderCommand` once with the whole list of lines that were not sent yet. The server creates or updates the order, prices every line again from the menu and works out the totals. A line the screen removed is removed on the server.
3. **Send to kitchen** (`SendToKitchenCommand`) takes only the lines that were not sent, marks them Sent and creates one `KitchenTicket` with its `KitchenTicketItem` rows. Printing the KOT is M10; the kitchen screen is M14.
4. The order status goes Draft, then InKitchen on the first send. The table becomes Occupied when the order is first saved.

## Rules

* **Prices come from the server.** The screen sends item, size, add-ons and quantity; the price is read from the menu. Only an open-price item takes a typed price. An item that is off (`IsActive`) or out (`IsAvailable`) cannot be added to an order; a line already on the order is not re-checked.
* **Sizes and add-ons** are checked: a size is needed when the item has sizes; add-ons must belong to the item; each group needs at least `MinSelect` (or 1 when required) and at most `MaxSelect`.
* **Dine-in** needs one or more free or reserved tables (several tables can be chosen when the order is created; moving or merging tables is M16). **Takeaway** gets a token: the next number of the day for the branch, counted on the business date of the business time zone.
* **Order number** comes from `NumberSequenceService` (`DocumentKinds.Order`). A repeated request with the same `ClientRequestId` returns the first order instead of creating a second one.
* **Customer is optional, always.** An order saves with no customer, no name and no phone, for dine-in and for takeaway. A customer is only needed for credit sale (M21), loyalty and group discounts (M41, CUS-09) and delivery (M18). So the screen never asks for one:
  * **Dine-in:** only Guests is shown. A small link "Add customer name or phone (optional)" opens the fields.
  * **Takeaway:** two optional boxes, Name and Phone (the name is what the counter calls out; the token is the number). They are saved as plain text on the order (`CustomerName`, `CustomerPhone`).
  * **Saved customers are suggested, not searched:** when the typed phone (5 digits or more) matches a saved customer, a button "Saved customer: name" appears. One tap attaches that customer (needed for credit and discounts). A blocked customer is refused (server and screen). Nobody is created automatically.
* **Group discount:** when a customer whose group has a discount is attached, that percent is added as a bill discount ("Group discount: name") and removed again if the customer is removed or changed. See assumption 3.
* **Hold:** only an order that was not sent yet can be held. A held order cannot be edited until it is resumed; a held dine-in order keeps its table.
* **Discount** (percent or amount) on the whole bill or on one sent line; a value of 0 removes it. Items with "allow discount" off are left out. One bill discount at a time (a new one replaces the old one). A user may discount alone when they have `Discount.Apply` and the discount is inside the limit of their role (`ApprovalLimit`: percent and amount). Otherwise a manager PIN is needed. The Owner and the SuperAdmin have no limit.
* **Void a sent line:** reason compulsory. Needs `Order.Void`, or a manager PIN. The kitchen ticket item is marked cancelled. A line that was not sent yet is simply removed on the screen (no reason).
* **Cancel an order:** reason compulsory when there are lines. Needs `Order.Void` or a manager PIN when something was already sent. Open kitchen tickets are cancelled and the tables are freed. An order that has payments cannot be cancelled here (returns, M20).
* **Manager PIN:** the screen asks `IApprovalService` (M03), then sends the `ApprovalId`. The server checks that the approval is of the right type, belongs to this order and this user, covers the amount and is not older than 10 minutes. The reason codes (Void, Cancel, Discount) are the ones created at registration; a business created before M09 gets the standard ones the first time they are asked for.
* **Totals** use `BillCalculator` (the M05 rules): items total, minus discounts, then service charge, tax and rounding from the business settings. Voided lines are not counted.

## Assumptions (not in the SRS; confirmed by the owner in the M09 plan unless marked)

1. One kitchen ticket per send, not split by station (station routing is M16). `OrderItem.StationId` is stored for that later step.
2. A held order: only Draft orders (nothing sent yet). *(Changed from the plan, which also allowed running orders; the SRS does not say.)*
3. The group discount is added automatically when the customer is attached. *(Not asked; the SRS says groups store a discount that the order applies. Say if it should be a button instead.)*
4. Tax is worked out on the whole bill from the taxes marked "Add to every new bill" (the M05 assumption). `MenuItem.TaxRateId` and `PriceIncludesTax` are not used yet, and `OrderItem.TaxRateId`, `TaxRatePercent` and `TaxAmount` stay empty. Decide with M11.
5. Service charge applies to every order type (the M05 rule has no order-type setting).
6. A changed line (quantity, size, add-ons) loses its own line discount; the manager applies it again.
7. A takeaway token is the day's highest token plus one. Two takeaway orders created in the same instant could get the same token (there is no unique index). Fix with a counter row if this is seen.
8. Order.Status Confirmed and PendingApproval are not used in M09. `Order.ShiftId` stays empty until shifts (M15).
9. Every user with `Order.View` sees every open order of the branch, not only their own (needed to hand a table over).
10. The test buttons on the floor map (M07) are left in place. They cannot change a table that has an open order. Remove them when you wish.

## Not in M09 (later modules)

Printing the KOT and invoice (M10), kitchen screen (M14), paying and the bill (M11), split bill, transfer and merge tables (M16), delivery orders (M18), returns (M20), course numbers, seat numbers, rush and VIP marks (kitchen phase).

## Audit actions

`order.created`, `order.updated`, `order.sent_to_kitchen`, `order.held`, `order.resumed`, `order.discount.applied`, `order.discount.removed`, `order.item.voided`, `order.cancelled`.

## Permissions

No new permission. `Order.View`, `Order.Create`, `Order.Void`, `Discount.Apply` already exist. Role defaults: Waiter and Cashier have Order.View and Order.Create; Manager also has Order.Void and Discount.Apply. Existing businesses already have these roles from M02. Waiters and cashiers need a manager PIN to discount (no `Discount.Apply`) and to void a sent line (no `Order.Void`). The Manager role's discount limit is the one set in Roles.

## Manual checks (the "done when" of the Development Flow)

1. **Dine-in:** Tables, tap a free table, New order. Add 2 simple items (one tap each) and one item with size and add-ons. Press Send to kitchen. The table turns Occupied (orange), the order shows status InKitchen and the items show Sent. Check in the database that one `KitchenTickets` row and its `KitchenTicketItems` exist.
2. **Add more later:** add one more item to the same order, Send again. Only the new item is in the new ticket.
3. **Speed:** a typical order (table, 3 items, send) takes under 30 seconds and 10 taps.
4. **Takeaway:** New takeaway, add items, type a name and phone, Save. The order gets Token 1; the next one Token 2.
5. **Hold:** add items, Hold, then open the order from Orders (filter "On hold") and Resume.
6. **Customer:** save an order with no name and no phone (dine-in and takeaway): it must work. Type only a name: it shows on `/orders`. Type the phone of a saved customer: the suggestion button appears; tap it and the customer is attached. A blocked customer (block one in Customers) is refused. A customer whose group has a discount gets the group discount.
7. **Discount as Waiter:** a waiter applies 10%: the manager PIN box opens; with a manager's username and PIN the discount is applied. As Manager within the limit: no PIN. Above the limit: PIN of a higher role, or refused.
8. **Void:** as Waiter, void a sent item: reason, then PIN. The line shows Voided and the total drops. Voiding an item that was not sent is just Remove.
9. **Cancel:** cancel an order with a reason. The table turns Free and the kitchen ticket is cancelled.
10. **Totals:** with service charge and a default tax turned on in Settings, the total on the order equals the test bill of the same amount (Settings, Billing).
11. **Blocked license:** with an expired license, Save and Send are refused with the license message while viewing still works.
12. Open an order from the floor map ("Open order") and from `/orders`.
