# M10 KOT and Invoice Printing

Status: **written, built and run by the owner (bill opened in the print dialog). Not yet tried on a real thermal printer.**
**No schema change, so no migration.** `Printer`, `PrintLog`, `KitchenTicket` and `ReceiptTemplate` already exist. `PrintJobs` and `PrinterRoutes` are not used yet.

## Screens

- `/settings/printers` (Settings.View to look, Settings.Manage to change and test).
- Order screen: **Print bill**, **PDF**, **Kitchen tickets** (print, reprint, PDF, optional reprint reason).
- The KOT prints by itself on **Send to kitchen** when a network or USB printer is set up. A void or cancel prints a **CANCELLED** slip.

## How printing works

The server builds the slip content (`Application/Features/Printing`). The screen draws it as a picture (`rsPrint` in `app.js`, so Urdu is correct), turns it into ESC/POS and sends it through `IPrinterTransport`.

| Where the screens run | Network printer | USB printer | Print dialog / PDF |
|---|---|---|---|
| Desktop (standalone or connected) | yes | yes, on that PC | yes |
| On-premise server, `Printing:AllowServerPrinting = true` | yes, from the server | yes, a printer installed on the server | yes |
| Cloud (setting false) | no | no | yes |

The network address must be a private or loopback IP address. Default port 9100. USB printers are named exactly as in Windows. As a Windows Service the server only sees printers installed for its service account.

## Rules and assumptions (confirmed by the owner)

1. The bill is printed from the order: no invoice number or payment until M11.
2. A reprint adds DUPLICATE and creates no new kitchen ticket.
3. Cancel slips for voided lines and cancelled orders.
4. Language comes from the receipt template; with both, the business language.
5. TRIAL mark when the license is a trial and the template asks for it.

Also: a kitchen printer falls back to the receipt printer when there is none; one KOT per send; every try is written to `PrintLogs` (Printed, Browser, Failed). "Printed" means the bytes were sent, not that paper came out. "Browser" is logged when the dialog opens, even if it is closed. The QR and tax-breakdown template options are not used yet.

Not in M10: station routing, cash drawer, local print agent (M16).

## Manual checks

1. Add a network or USB printer (80 mm), press Test print: English and Urdu are readable, paper is cut.
2. Repeat on 58 mm paper.
3. Send an order: KOT without prices. Reprint from Kitchen tickets: DUPLICATE.
4. Void a sent line and cancel an order: CANCELLED slips.
5. Print bill: totals equal the order. Add an Urdu invoice template and set the business language to Urdu: the bill is right to left.
6. Switch the printer off and send: the order is sent, an error shows, the ticket is "Not printed".
7. Without a printer, PDF opens the print dialog (check in the desktop app too).
8. `PrintLogs` has one row per try.

## Slip design (18 Dec 2026)

Bill: business name, address and phone, "CUSTOMER BILL", details block, table QTY / ITEM / AMOUNT, add-ons indented, subtotal, discount, framed GRAND TOTAL, thank-you line. KOT: black banner with table or takeaway token, large quantity and name, add-ons with "+", notes with "»"; DUPLICATE and CANCELLED are black banners. Line kinds of `SlipLineDto`: text, rule (solid, dash, double), image, banner, box, space; `Lead` is the quantity column. The drawing code is `rsPrint` in `wwwroot/js/app.js`; the words of both languages are in `SlipText`.
