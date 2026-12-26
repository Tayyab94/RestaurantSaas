# M13 Live Notifications

No migration (the `Notifications` and `NotificationRecipients` tables already exist). One new package:
`Microsoft.AspNetCore.SignalR.Client` (connected desktop only).

## How it works

- **Events:** `NewOrder` (Send to kitchen) and `OrderReady` (Ready on `/kitchen`). Other kinds come with their modules.
- `NotificationPublisher` adds the rows in the same save as the order, then `Flush()` publishes them to `LiveBroker`.
- **Web and standalone desktop:** screens subscribe in-process (`LocalLiveConnection`).
- **Connected desktop:** `LiveHubForwarder` sends to `PosHub` (`/hubs/pos`), one group per user; `RemoteLiveConnection` receives.
- After a reconnect or sign-in the bell reads the unread list again, so missed items appear.
- `/kitchen`: open tickets of the last 24 hours, oldest first, refreshed on a new order and every 5 seconds.
- Every screen also reads the unread list every 5 seconds. This covers **two standalone desktops on one database**,
  where nothing can push from one PC to the other (alert within about 5 seconds).
- Ready marks the whole ticket. The order becomes `Ready` when no other ticket of it is still being cooked.
- Notifications older than 2 days are deleted (at start-up, and every 6 hours on a server).

## Set up once

Sign out and in again (Owner gets `Kitchen.Update` at start-up). For an existing business give `Kitchen.Update`
to the Manager and Kitchen roles in Roles. New businesses get it automatically.

## Who receives

| Event | Users |
|---|---|
| New order | Users with `Kitchen.Update` who are **assigned to the branch** |
| Ready | The order's waiter, and users with `Payment.Take` assigned to the branch |

The person who did the action is not alerted. An Owner without a branch assignment gets no alerts.

## Assumptions (confirmed by the owner)

In-app toast and sound only (no Windows or browser native notification yet). The `/kitchen` menu entry follows the
"Kitchen display" module switch (off by default for Cafe, Bakery and Retail; switch it on in Settings, Modules).
One server instance (a cloud farm would need a SignalR backplane).

## Manual checks

1. Build: web and desktop.
2. Users: a waiter, a kitchen user and a cashier, all assigned to the branch. Use three browsers or private windows.
3. Click once on each screen (browsers allow sound only after a click).
4. Waiter sends an order: the kitchen gets sound, toast and the ticket in about 1 second. The waiter gets nothing.
5. Add an item and send again: the kitchen is alerted again.
6. Kitchen taps Ready: waiter and cashier are alerted; the order shows `Ready`.
7. Close the kitchen browser, send an order, open it and sign in: the missed item is in the bell, with sound after a click.
8. Turn a tablet's WiFi off for one minute, send an order, turn it on: the item appears.
9. Connected desktop: stop the server (icon shows offline or reconnecting), start it: icon returns to online and alerts arrive.
10. Two kitchen screens tap Ready on the same ticket: only one alert is sent.
11. Another branch and another business receive nothing.

## Two laptops, both Standalone, database on laptop A

12. Waiter on A, kitchen on B: sound, popup and ticket on B within about 5 seconds.
13. Ready on B: popup on A within about 5 seconds.
14. Disconnect the network cable of B: the icon on B shows Offline. Reconnect: missed items appear.
15. Both laptops have the same clock time (ticket ages use the PC clock).

## Not in M13

Kitchen columns, start cooking, item-by-item ready, late timer (M14). Served, item-out alerts, native toasts, mobile.
