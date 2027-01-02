# M15 Shifts, cash and day close

Status: written, not compiled or run. No migration (the tables already exist).

## Rules
- Setting "Use shifts" (Shift screen, `Settings.Manage`), on by default.
- On: one open shift per cashier and branch. If none is open, the first payment opens one with 0 opening cash.
  Money already in the drawer can then be recorded with "Cash in".
- Off: payments have no shift, there is no cash in or out, and the Z-report has no drawer part.
  It can be turned off only when no shift is open.
- Expected cash = opening + cash sales + cash in - cash out.
- Cash out cannot be more than the expected cash.
- A day can be closed when there is no open shift and no unfinished order up to that date.
- A closed day keeps its Z-report and takes no new orders. Reopen needs `Day.Reopen`.
- Cut-off hour 0 to 11 (business setting): sales before that hour belong to the day before.

## Permissions
`Shift.Manage`, `Day.Close`, `Day.Reopen`. New businesses get them by role. For an existing business,
add `Shift.Manage` to Cashier and Manager, and `Day.Close` to Manager, on the Roles screen.

## Not included
Tips (FR-M15-06), "no sale" drawer opening and the drawer hardware (M16), expenses and returns in the Z-report.
Excel export of the Z-report.

## Manual checks
1. Take a payment without a shift: a shift opens with 0 opening cash.
8. Turn shifts off with a shift open: refused. Close it, turn off, pay, close the day.
2. Open with 1000, sell 500 cash and 300 card, cash out 100. Expected cash is 1400.
3. Count 1390: difference is -10.
4. Try to close the day with an open shift or unpaid order: refused with the reason.
5. Close the day. Z total sales equals total payments and the daily sales report of that date.
6. Take a new order for the closed day: refused. Reopen, order, close again: same Z number.
7. Two PCs: each cashier sees their own shift and drawer.
