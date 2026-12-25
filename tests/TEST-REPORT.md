# Expences API - database test report

Run: `dotnet test` (679 tests, ~10 s). Every test uses a real relational database: SQLite in memory by default, or SQL Server
when `EXPENCES_TEST_SQLSERVER` is set to a connection string (each test then creates and drops its own database).
Each test writes through the real service, then reads the rows back with a separate database context.

| Module | Tests | Insert | Update | Delete | Validation | Result |
|---|---|---|---|---|---|---|
| All 88 forms (every menu / submenu, `AllFormsDbTests`) | 530 | yes | yes | yes | required, type, option, fake image, required-only | pass |
| Records (`RecordModuleTests`) | 17 | yes | yes | yes, by id and by key | key, unknown fields, limit 5000, user isolation | pass |
| Wallet and Shopping, FASTag (`WalletScenarioTests`) | 13 | credit/debit, bank/cash | edit | delete | kind, account, amount, mode | pass |
| Items (`ItemModuleTests`) | 15 | yes | yes | yes, cascades to records | name, icon, image, details, limit, isolation | pass |
| Menus (`MenuModuleTests`) | 12 | yes | rename / hide | yes, cascades to records | name, duplicates, icon, isolation | pass |
| Auth / OTP (`AuthModuleTests`) | 14 | user + default items + hashed OTP | OTP used / attempts | - | OTP, expiry, tries, resend gap, hourly cap, email | pass |
| Uploads (`UploadModuleTests`) | 4 | row + file | - | row + file | bytes decide the type, size, storage | pass |
| Security (`SecurityModuleTests`) | 4 | - | - | - | JWT, hasher, key length | pass |
| Existing: Form validator, Email | 26 | | | | | pass |
| Server-side rule gaps (`ServerSideRuleGapTests`, `WalletRefundOnUpdateTests`) | | | | | Aadhaar, Item rules, Cash screenshot, wallet debit rules | pass (fixed since the first run) |
| Number rules on every form (`AmountRuleTests`) | 17 | | | | > 0 for required numbers, no leading zeros or `1,000`, negatives, text, upper limit | pass (fixed in `FormValidator`) |
| Transactions (`TransactionTests`) | 5 | purchase + debit | edit rolls back | delete / item delete / clear form roll back | refund failure leaves every row unchanged (SQLite trigger; skipped on SQL Server) | pass |
| Upload download links (`UploadDownloadTests`) | 4 | row + file | - | link and file gone | owner only, no storage configured | pass |
| User journey (`JourneyTests`) | 1 | register, item, records, wallet, upload | edit with refund | everything deleted | DB read back after each step, a second user isolated | pass |

All tests pass. The number rules that were failing are now enforced by `FormValidator` (required numbers above 0, digits and one decimal point only, no leading zeros).

Not covered: sharing and Excel download (done in the browser, the app's `src/utils/xlsx.js`; the API has no such endpoint), HTTP controllers / middleware / cookies, S3 and SMTP themselves, and `deploy/new-features.sql` (SQL Server only).
