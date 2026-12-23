# Bug review, section by section

A read through the code for bugs, one section of the app at a time. Investigation only: nothing here is fixed yet.
Each finding was found by reading the code and was not reproduced in the running app, unless it says so.
"Plausible" means the code allows it but one link in the chain was not traced.

Sections: Business (done), Mail, Planner, Computer, Tools, Settings, the shell and what runs across pages.

## Business

Read: quote and invoice rules, the document editor, numbering, deposits, payments, emailing, the Xero client and its
drafts, sending, voids, credit notes and payments, the payment, document and client watches, the books, retainers,
renewals, recurring costs, the bank statement import, the Money page, Reports, Studio, the quotes and invoices list,
the spreadsheet import, statements and reminders, the client page.

Not read: bank matching heuristics, the supplier bill PDF reader, Cards and Shops, the Expected and Books page view
models, and the client page's onboarding, people, projects and folder parts (scanned for risky saves only).

### Serious

- **B1. Removing a payment on the Money page leaves the invoice paid.** `MoneyViewModel.cs` `Delete` removes the money
  entry only. There is no way to take a wrong payment off an invoice made in Ignis.
- **B2. Changing the customer on a draft keeps the old customer's email and address.** The editor only swaps the name
  (`DocumentEditorViewModel.Build`). The PDF prints the old address (`DocumentSheets.Addressed`), and the mail's To
  falls back to the old email when the new client has none (`OwnDocumentMail.AddressFor`). Happens on a copy of, or a
  draft from an assistant, Xero or a spreadsheet that carries an address or email.

### Medium

- **B3. A payment reversed in Xero is never noticed.** Settled invoices are not checked again
  (`Receivables.NeedsChecking`). For invoices made in Xero the amounts refresh but it still says Paid
  (`XeroDocumentWatch`, `Settled = fresh.Settled ?? current.Settled`). A quote marked accepted never becomes Invoiced.
- **B4. Deleting the newest invoice frees its number** when not signed in to the sync server
  (`OwnInvoicing.NextNumber` is the highest still in the list plus one). The delete tip says it isn't used again.
- **B5. Renaming a client strands their retainers and credit held.** Both go by name (`Retainer.ClientName`,
  `ClientCredit.Held`); the page only warns about quotes and invoices.
- **B6. A deleted client comes back from Xero** if it was made by hand and linked to a Xero contact later.
  `XeroClientWatch` only skips ids of the form `xc-…`.
- **B7. Removing a paid bill's expense on the Money page leaves the bill paid.** Same cause as B1.
- **B8. A zero-rated client on a VAT registered company gets VAT in Xero.** The tax type sent comes from the company
  alone (`CompanyBilling.XeroTaxType`). Ignis then reports a mismatch. Not Webignite itself.
- **B9. Books count VAT as income for a VAT registered company.** `Postings.Income` posts the invoice total. Not
  Webignite itself.
- **B10. Reports and the income projection ignore the company picked.** The Month tab follows it
  (`ReportsViewModel.Refresh`, `MoneyViewModel.UpdateIncome`). Only with more than one company.

### Low

- **B11.** Two companies without number prefixes can issue the same number; the clash warning shows when all
  companies are listed together. Plausible.
- **B12.** Creating a draft in Xero saves the whole record at each step (`XeroDraftsFor` passes `Documents.Put`), so a
  change made in those seconds is lost.
- **B13.** Bank CSV rows that can't be read are skipped silently (`BankStatements.ReadCsv`): amounts in brackets, a
  trailing minus, unlisted date formats.
- **B14.** Unticked "Maybe" bank lines are marked seen and never offered again (`MoneyViewModel.AddBankLines`).
- **B15.** An invoice reopened after sync keeps its old paid date (`OwnInvoicing.Settle`).
- **B16.** Monthly renewals on the 29th to 31st drift to the 28th for good (`RenewalRules.Renewed`).
- **B17.** Correcting a renewal's date after its invoice was drafted makes a second draft (`InvoiceKey` holds the
  date).
- **B18.** Renewed has no Undo: the date moves on and an expense is added.
- **B19.** "Invoiced this year" counts a deposit twice on the client page and in Studio (`ClientMoney`, `StudioMap`).
  Studio also uses a rolling 12 months and includes Xero drafts.
- **B20.** Studio shows "Work under way" for as long as an old quote was never answered, expired or not.
- **B21.** "Tax year so far" on Reports includes entries dated in the future.
- **B22.** A statement can list an invoice twice: one taken over from Xero that Xero still has as approved, with Xero
  switched back on (`Statementing.DraftAsync`). Plausible.
- **B23.** The spreadsheet import keeps a Total that differs from the lines, with no tax or discount to explain it
  (`DocumentImport.Build`).
- **B24.** The retainer editor saves the copy it opened, so a pause made meanwhile is undone.
- **B25.** Renewal expenses and new bank lines carry no company, so they show under every company.

### Needs a test against Xero

- **B26.** A draft Xero turned down is sent again under the same idempotency key (`<id>-document`) with a changed
  body.

### Checked and fine

Client logins are encrypted, not synced and not shown to assistants. Voiding from the list asks first. A removed
monthly cost does not come back. Retainer drafts are keyed so two PCs make one. The books balance for deposits,
credits, voids and lapsed discounts. The accountant's CSV escapes commas and quotes. Xero token refresh is serialised
and a failed refresh is caught. A Xero contact is only used when the name matches.
