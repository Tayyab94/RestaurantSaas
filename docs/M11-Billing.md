# M11 Billing and Payments

Written 19 December 2026. **Not compiled or run yet** (no .NET SDK where it was written). No migration: every table and column used (`Invoice`, `InvoiceItem`, `InvoiceTax`, `Payment`, `PaymentMethod`) already exists.

## How it works

1. **Bill and pay** on the order screen saves the order and opens `/orders/{id}/pay`. The tables of the order turn to Billing (purple).
2. The cashier pays the whole bill, or splits it first:
   - **By items:** tick the items, "Make invoice for N item(s)". Repeat for the next guest. The invoice that takes the last items gets everything that is left, so the invoices always add up to the order total exactly.
   - **Equal parts:** 2 to 10 parts. The last part takes the remainder.
3. **Payment:** one amount per method (Cash, Card, Online...). Cash can be more than the amount due: the difference is the change. Card and other non-cash methods can never be more than what is due. A method that needs a reference (Card by default) asks for it.
4. When the last invoice of the order is paid, the order becomes Completed and its tables become Free.
5. The receipt is printed with the same slip code as the M10 bill (`GetInvoiceSlipQuery`). It prints by itself only when a real printer is set up; otherwise use **Print** or **PDF** (print dialog). A receipt printed before is marked DUPLICATE. `Invoice.PrintCount` counts printed receipts.
6. **Invoices** (menu) lists the invoices of a day with search by invoice or order number, Reprint and PDF.

## Rules and assumptions (please confirm)

- An invoice for some items is worked out with `BillCalculator` on those items. The bill discount is shared by the discountable amount. A fixed tax is a flat amount per bill, so it goes on the last invoice.
- Equal-split invoices show one line ("ORD-... share 1 of 3"), not the items.
- **Part payment is allowed.** The invoice becomes Part paid, the order stays open and the table stays Billing until everything is paid.
- **Customer credit (Udhaar) is hidden and refused** until M21 (the customer ledger).
- **Tips are not in M11** (Phase 2). `Payment.TipAmount` is 0. `ShiftId` stays empty until M15.
- A bill with a zero total cannot be paid here.
- **Once an invoice exists the order is fixed** (no new items, discount, void, hold or cancel). Cancel the unpaid invoices first (Cancel button). Equal parts are cancelled together. An invoice with a payment cannot be cancelled: that is a return (M20).
- Unsent lines can be billed (no kitchen is needed for a counter sale).
- A line cannot be split across invoices (4 burgers go on one invoice). Split by seat comes later, when the order screen sets seat numbers.
- Double tap and retry are safe: `ClientRequestId` on the invoice and on the first payment of a request.
- The cash drawer does not open yet (M16). Keyboard shortcuts F8 and Ctrl+P are not added yet.

## New permissions

`Payment.Take` (bill and take payments) and `Invoice.View` (invoice list, receipt, reprint). Owner gets them at start-up. **Manager and Cashier of existing businesses must be given both in Roles.** New businesses get them from `SystemRoles`.

## Changes to M09 and M10 code

- `OrderLoader.LoadOpenAsync` and `SaveOrder` refuse a change once the order has an invoice (`order_billed`).
- `LogPrintHandler` adds one to `Invoice.PrintCount` when a receipt is printed.
- `SlipText` has six new words (English and Urdu): Invoice, Invoice No, Received, Change, Balance due, Paid.

## Manual checks

1. Takeaway order, 2 items, tax and service charge on. Bill and pay, Cash with the exact amount: order Completed, receipt shows the invoice number, payment and no change.
2. Cash 5000 for a 1,522 bill: change 3,478 shown on the screen and on the receipt.
3. Cash 500 + Card 1,022 (with reference): both lines on the receipt. Card more than the due amount: refused.
4. Dine-in order: table is Billing on the pay screen, Free after payment. Back to order before paying: table is Occupied again.
5. Split by items (two guests): the two invoice totals add up to the order total. Pay each one. Order Completed only after the second.
6. Split equally by 3: the three totals add up to the order total (the last part takes the cent or rupee left).
7. Part payment: pay less. Invoice shows Part paid, order stays open. Pay the rest.
8. Cancel an unpaid invoice, change the order, bill again.
9. After an invoice exists, try to add an item or discount: refused with "already billed".
10. Reprint from Invoices: the second print says DUPLICATE and Print count goes up.
11. Cashier without `Payment.Take`: no Bill and pay button and the page is refused.
12. Expired license: payment is refused with the license message.
