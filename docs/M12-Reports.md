# M12 Basic Reports and Dashboard

Written 21 December 2026. **Not compiled or run yet** (no .NET SDK where it was written). **No migration**: every table and column used already exists. **No new package** (the Excel file is built by a small writer in `Shared.UI`).

## How it works

1. **Reports** (menu: Management > Reports, `/reports`, permission `Report.View`). Tabs: Daily sales, Monthly sales, Items, Categories, Payment methods, Waiters, Tax.
2. Every report has a **From / To** date, a **Branch** filter (shown when the user has more than one branch; default all branches) and quick periods (Today, Yesterday, Last 7 days, This month, Last month).
3. **Print / PDF** opens the print dialog with the report only; choose "Save as PDF" there for the PDF. **Excel** saves an `.xlsx` file with the same table, the totals row, the check line and the notes.
4. Under every report a **check line** shows that the report total equals the same figure taken straight from the invoices (green), or a red "Difference found" message. This is the "done when" of M12.
5. **Dashboard** (`/`) shows real numbers for all branches of the business: today's sales (with the change against yesterday), open orders, tables occupied, sales of the last 7 days, orders by type, top 5 items of today and the latest orders of today.
6. **Pending deliveries, Cash in drawer and Low stock show N/A.** Their modules (Delivery M18, Shifts M15, Inventory M26) are not built. Show real numbers when those modules arrive.

## What counts as a sale (assumptions, confirmed by the owner)

- A sale is a **sale invoice that is Paid or Part paid**. Open (unpaid) and cancelled invoices are left out. The **full invoice total** counts, even for a part-paid invoice. One definition for all: `ReportScope.SoldInvoices` (used by every report and by the dashboard).
- The date is the invoice `BusinessDate` (the business's own day). Credit notes (returns, M20) are not included yet; when M20 is built, decide how returns reduce sales.
- **Total sales** = the invoice `TotalAmount` (with tax, service charge and round off). The daily and monthly reports also show items total, discount, service charge, tax and round off. A delivery charge column appears only when a delivery charge exists.
- **Items and Categories** come from the invoice lines. Columns: quantity, sales before discount, line discount, net sales. The bill-level discount, service charge and tax are not in the lines, so these totals are smaller than total sales. The check compares "sales before discount" with the items total of the invoices.
- A bill **split in equal parts** has no item lines. Its amount is shown in one row "Equal-split bills (items not listed)" so the total still equals the invoices.
- **Payment methods** show the money received per method (`Payment.Amount`, cash without the change given back). The check compares it with the paid amount of the invoices. It can be smaller than total sales when invoices are part paid.
- **Waiters** use the waiter who took the order (`Order.WaiterId`). Cashier-wise comes later (M33).
- **Tax** comes from `InvoiceTax` per tax name and rate. The taxable amount is not added up, because one amount can carry more than one tax. The check compares the tax total with the tax of the invoices.
- Dashboard: "orders by type" counts completed orders of the last 7 days. Sales cards, chart and top items are only worked out when the user has `Report.View`; a waiter or cashier sees open orders, tables and recent orders only.
- A report period can be at most 366 days.

## Files

- Contracts: `Dtos/ReportDtos.cs` (`ReportKinds`, `ReportDto`...), `Dtos/DashboardSummaryDto.cs` (new shape: no demo flag, no deliveries, cash or low stock), `Services/IReportService.cs`.
- Application: `Features/Reports/ReportSupport.cs`, `Features/Reports/GetReport.cs`, `Features/Dashboard/GetDashboardSummary.cs`, `Services/LocalReportService.cs`.
- Web: `Endpoints/Modules/ReportEndpoints.cs` (`GET /api/v1/reports/{kind}?from=&to=&branchId=`).
- Shared.UI: `Pages/Reports/ReportCenter.razor`, `Pages/Dashboard.razor`, `Services/ReportFiles.cs`, `Services/ReportWorkbook.cs`, `Services/Remote/RemoteReportService.cs`, JS `rsReport` in `wwwroot/js/app.js`.

## Manual checks

1. Make 3 or 4 paid invoices on one day (cash and card, one with a discount). Open Reports > Daily sales for that day: total sales equals the sum of the invoice totals in Invoices. The check line is green.
2. Cancel an unpaid invoice and leave one unpaid: neither is in the report.
3. Part pay one invoice: the Daily report counts its full total; Payment methods shows only the money received; the check lines are still green.
4. Split a bill equally: Items shows the extra row "Equal-split bills (items not listed)"; the check line is green.
5. Items, Categories, Payment methods, Waiters and Tax: every check line is green for the same period.
6. Monthly sales: the total equals the sum of the Daily rows of that month.
7. Branch filter (business with two branches): one branch's total plus the other's equals "All branches".
8. Print / PDF shows only the report; Excel opens with numbers (not text), a bold totals row and the check line. A menu item named `=1+1` stays text.
9. Dashboard: today's sales equals Daily sales for today. Open orders equals the Orders list. Tables occupied equals the floor map (Occupied + Billing). Pending deliveries, Cash in drawer, Low stock show N/A.
10. Sign in as a Cashier or Waiter (with `Dashboard.View` but no `Report.View`): the dashboard has no sales cards, chart or top items, and Reports is not in the menu; opening `/reports` is refused.
11. Desktop app: check that Excel saves a file (see "Open points").

## Open points

- **Excel save in the MAUI desktop app is not checked.** The file is saved by the browser's download in the WebView. If WebView2 does not save it, add a MAUI file-save service later.
- Branch access: like the other lists, the branch id is taken from the request; the server does not yet limit a manager to the branches assigned to him (same as Orders and Invoices).
- `DailySalesSummary` (stored summary) is not used: reports read the invoices directly. Add it with the day close (Phase 2) only if the reports become slow.
