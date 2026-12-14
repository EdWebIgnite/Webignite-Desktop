# Billing test checklist: before leaving Xero

Run this on your own PC with a test client (for example "Test Client", with your own email address) before you move your billing off Xero. Each step says what to do and what you should see. Tick it off when it passes; if it doesn't, note what you saw and send it to Claude.

Before you start, either untick **Use Xero** in Settings, Xero (Ignis then does all the billing, and asks first), or keep Xero and tick **Make quotes and invoices in Ignis instead of Xero** in Settings, Quotes and invoices. Check your branding, bank details and next numbers are right.

## 0. Taking over from Xero (only when you untick Use Xero)

- [ ] **Untick Use Xero.** It asks first and says how many quotes and invoices still open in Xero will be run in Ignis. Say yes: the note under it says how many were taken over, and Xero's buttons are gone everywhere.
- [ ] **Open one that was taken over.** It keeps its Xero number and amount owed, and a payment recorded here counts against it.

## 1. Quote

- [ ] **Make a quote by hand.** Quotes, New quote, pick Test Client, add two priced lines and one text line. You should see the total update as you type and "Saved" with a time a moment after you stop.
- [ ] **See it as a PDF before it's final.** It should say Draft at the top and have no Pay now link.
- [ ] **Make it final and email it.** It gets the next quote number, the mail opens with the PDF attached and your branded layout. The valid until date is 30 days (or your setting) from today.
- [ ] **Close the mail without sending.** The quote's row says "Final, not emailed".
- [ ] **Email it again from the right-click menu and send it.** The row now says Sent. Check the mail in your inbox: amounts, number and PDF all agree.
- [ ] **Client accepted.** Click Client accepted on the quote. It moves to accepted and drops off "Waiting on clients".

## 2. Deposit

- [ ] **Bill a deposit on the accepted quote** (50%). A draft deposit invoice opens for half the quote's price.
- [ ] **Make it final, email it, record the payment.** Record payment, full amount, today. It shows Paid.

## 3. Final invoice

- [ ] **Make an invoice from the quote.** It is for the full price, and once made final it shows a "Less deposit" line and asks only for the rest.
- [ ] **Try to void the deposit invoice.** The Void button is gone and a note says the final invoice already takes it off.
- [ ] **On the quote**, the link says "Invoiced as INV-…" with the final invoice's number.

## 4. Payments, credit notes, reminders

- [ ] **Record a part payment** on the final invoice. The row says Part paid and shows what's still owed.
- [ ] **Make a credit note** for a small amount. It gets CN-… and the amount owed drops by that much.
- [ ] **Draft a chase (reminder)** from the right-click menu and send it. Overview and the morning summary should stop offering a reminder for it until the next one is due.
- [ ] **Draft a statement** for Test Client from their page. Only what's still owed is listed, in the right currency.
- [ ] **Record the rest.** It shows Paid; the statement now says they owe nothing.

## 5. Discount on time

- [ ] **Make an invoice with a 10% discount** and a due date a few days back. Record a payment for the discounted amount dated on or before the due date. It is accepted and shows Paid.
- [ ] **Try a payment of the full price** dated before the due date on another such invoice. It is refused with a note that the discount holds.

## 6. Client credit and time

- [ ] **Pay more than owed.** On an invoice made here, Record payment for R 200 more than owed with "Keep anything paid over as credit" ticked. It shows Paid, and Test Client's page says R 200 credit held.
- [ ] **Use the credit.** Make the next invoice final, open Record payment and click Use R 200 credit. What's owed drops by R 200 and nothing new shows under Money.
- [ ] **Pay credit back.** Make some credit again, then on Test Client's page click Pay it back and record it. The credit goes to nothing.
- [ ] **Bill time.** Log an hour for Test Client (with an hourly rate), then on Time, Invoice this time, Everything not billed yet. A draft opens; the time shows Billed. Try again: it says all their time is billed already. Delete the draft and the time can be billed again.

## 7. Claude or ChatGPT

- [ ] **Ask for a quote by part of the client's name** ("make a quote for Test for a logo at R2 500"). It is for Test Client, with the price on the line (not R0), under To approve.
- [ ] **Ask it to change one line's price.** Open the quote first and leave it open; press Back after the change. The change is still there.
- [ ] **Ask what Test Client still owes.** It should give the amount owed on invoices made in Ignis.
- [ ] **Ask it to bill last month's invoice again.** A copy with today's date waits under To approve.
- [ ] **Check Settings, Claude and ChatGPT.** Each thing it did is listed.

## 8. Two PCs (if you use both)

- [ ] **Record a payment on one PC**, wait for sync, open the invoice on the other. The payment is there and the amount owed matches.
- [ ] **Numbers from the server.** Make a quote final on one PC and another on the other PC straight after. They get the next two numbers, never the same one.
- [ ] **No signal.** With the internet off, make an invoice final and email it. It says it waits for signal; turn the internet back on and within a minute it gets its number and goes, with a note.

## 9. Clean up

- [ ] **Delete the test quotes and invoices** (right-click on the list, Delete). Anything never in Xero goes, with its payments, on both PCs; Undo brings it back if you delete the wrong one. Delete only works like this while billing is being tested.
