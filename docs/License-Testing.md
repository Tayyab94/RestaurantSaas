# Testing the license in development

For the developer. In a Debug desktop build the app is its own License Server (embedded), so every state below can be tested on one PC. The license file is `%LocalAppData%\RestoPOS\license.lic`; the dev signing key is `%LocalAppData%\RestoPOS\dev-license-signing.pem` (do not delete it while a license file exists, or the file no longer verifies).

## What each state does

| State (shown on `/license`) | Selling (`[RequireActiveLicense]`: orders, payments) | Everything else |
|---|---|---|
| Active, Trial, Expiring, Grace | allowed | allowed |
| Expired | **blocked** | allowed |
| Tampered, ClockError, Mismatch, Revoked | **blocked** | allowed |
| NotActivated (never activated, or after Deactivate) | **blocked** | **blocked** on desktop and on-premise, except sign-in and the license pages |

"The license was changed and is not valid" is the **Tampered** state. It is the license guard working, not an order bug: taking an order (Save, Send) is selling, so it stops. Viewing screens still works.

## Why Tampered happens (find the exact reason)

The last checks are written to the table `LicenseCheckLogs`. Look at the newest row:

```sql
-- SQL Server
SELECT TOP 5 CheckedAt, Result, ReasonCode, RecordSequence FROM LicenseCheckLogs ORDER BY CheckedAt DESC;
-- PostgreSQL (quote the names)
SELECT "CheckedAt", "Result", "ReasonCode", "RecordSequence" FROM "LicenseCheckLogs" ORDER BY "CheckedAt" DESC LIMIT 5;
```

| ReasonCode | Meaning | Usual dev cause |
|---|---|---|
| `record_chain` | the saved license history (`LicenseRecords`) does not add up | rows of `LicenseRecords` edited or deleted by hand, or the database was restored from another copy |
| `same_sequence_other_signature` | the file has the same version number as the last record but a different signature | a license file copied over from another run, or Deactivate and activate repeated with an old file |
| `clock_mark` | the saved time mark (`LicenseClockMarks`) was changed | database edited, or restored |
| `bad_signature`, `unknown_key`, `malformed` | the file `license.lic` does not verify | file edited, or the dev signing key (`dev-license-signing.pem`) was deleted or replaced after the file was made |

## Get out of Tampered (development only)

1. Close the app.
2. Delete `%LocalAppData%\RestoPOS\license.lic`.
3. Remove the old history so a new license starts clean:
   ```sql
   DELETE FROM LicenseRecords;       -- PostgreSQL: DELETE FROM "LicenseRecords";
   DELETE FROM LicenseClockMarks;    -- PostgreSQL: DELETE FROM "LicenseClockMarks";
   ```
4. Start the app. The state is NotActivated. Open the Activation screen and enter a key, or press Start free trial.
5. If the key or trial is refused as already used on this PC, that record is on the embedded server side (activations); use a new key made in the SuperAdmin area (License keys), or deactivate the old activation there.

Never do steps 2 and 3 on a real customer installation. There the answer is "contact support".

## Test each state on purpose

| To get | Do |
|---|---|
| **Active** | Activate a key (SuperAdmin makes keys; 6 months, 12 months or lifetime). `/license` shows Active and days left. |
| **Trial** | Start free trial on the Activation screen. Selling works; the banner counts the days. |
| **Deactivated (NotActivated)** | Owner opens `/license`, "Deactivate this PC", ticks the box. The server frees the PC, `license.lic` is deleted, and the whole app (except sign-in and license pages) stops. Enter the key again to continue. A cloud license cannot be deactivated here. |
| **Expiring or Expired** | Make a short key or edit the end date of the license on the License Server side, or move the PC date forward (then set it back, see ClockError). Expired blocks selling only. |
| **Grace** | Date after the end date but within 7 days: selling still works with a red warning. |
| **Tampered** | Open `license.lic` in a text editor, change one character, save, restart the app. |
| **ClockError** | Set the PC date to the past, after the system was used today. Set the date right again to recover. |

Test list for M09: with the state Active an order saves and sends; with Expired, Tampered or NotActivated the order screen shows the message and a link to the License page, and nothing is saved.
