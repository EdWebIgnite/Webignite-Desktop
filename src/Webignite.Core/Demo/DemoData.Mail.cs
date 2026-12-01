namespace Webignite.Core.Demo;

// Three weeks of mail in two mailboxes: Sam's inbox, which the assistant looks after (anyone wanting his time or
// money goes through it, family included), and Alex Mercer Books' office, where the publisher, agent, festivals and
// schools write and Alex sends on what she needs doing. Plus what the assistant sent from each.
public static partial class DemoData
{
    private static List<DemoMail> Mail(DateTimeOffset now)
    {
        var list = new List<DemoMail>();
        DemoMail Add(double hoursAgo, string name, string address, string subject, string body, string group, bool seen = false, bool flagged = false,
            string box = SamMailbox, bool toMe = false, string? pdf = null, string? pdfText = null)
        {
            var mail = new DemoMail($"demo-mail-{list.Count + 1:000}", name, address, subject, body, now.AddHours(-hoursAgo), group, seen, flagged)
            {
                Mailbox = box,
                ToName = toMe ? Me : box == SamMailbox ? Sam : Alex,
                ToAddress = toMe ? (box == SamMailbox ? SamMailboxAddress : BooksMailboxAddress) : box == SamMailbox ? SamEmail : AlexEmail,
                AttachmentName = pdf,
                AttachmentText = pdfText,
            };
            list.Add(mail);
            return mail;
        }
        const string Time = "wants-time", Money = "wants-money", Decide = "decision", Kids = "family", Fyi = "fyi";
        const string Books = BooksMailbox;

        // ---- Sam's inbox ----
        // What Sam asks for himself, from his phone.
        Add(1, Sam, SamEmail, "Train to London next week",
            "Hi Eddie,\n\nCan you book me on the early train to London next Thursday for the Pipeline Partners partners' day, and back the same evening? Standard is fine if it's under two hours, otherwise first.\n\nThanks,\nSam",
            Time, flagged: true, toMe: true);
        Add(22, Sam, SamEmail, "Voice note: this week's bits",
            "Transcript of a voice note from Sam (Recorder app):\n\n\"Morning. Three things. Send Fraser the pre-workshop questionnaire for Edinburgh. Get me two quotes for the Brightwater workshop lunch, nothing with nuts. And chase Kestrel on that invoice, nicely, before I see Ruth in Manchester. Cheers.\"\n\nAdded to ClickUp by Eddie.",
            Fyi, seen: true, toMe: true);
        Add(46, Sam, SamEmail, "Fwd: Speaker slot at the Northern Sales Summit",
            "Eddie, yes to this one as long as it isn't in Alex's launch week. Can you check her diary and reply to them?\n\nSam\n\n---------- Forwarded message ----------\nFrom: Northern Sales Network\nWe'd love Sam to give a 30-minute talk on fixing a leaky pipeline at the Summit in February.",
            Time, toMe: true);
        Add(76, Sam, SamEmail, "Lunch with Grace in January",
            "Eddie, I've not seen Grace since the summer. Can you find a lunch in January? She likes Fallow, and never before one.\n\nSam",
            Time, seen: true, toMe: true);

        // Clients, the partner firm and prospects wanting Sam's time.
        Add(2, "Daniel Okafor", "daniel@brightwaterlogistics.example", "Coaching: can we add a session for the new starters?",
            "Hi Sam,\n\nWe've taken on three new account managers. Could we add a 90-minute session for them in the week of the 14th? Mornings are best.\n\nDaniel", Time);
        Add(3, "Owen Fenwick", "owen@fenwickdental.example", "Re: Discovery call tomorrow",
            "Hi Eddie,\n\nLooking forward to speaking to Sam tomorrow. Will you send a Zoom link? I can't see one in the invitation.\n\nOwen", Time);
        Add(26, "Megan Doyle", "megan@harbourlanecoffee.example", "Re: Sales playbook quote",
            "Hi Sam,\n\nThanks for the quote. We're keen but would like to talk through the coaching days before we say yes. Is Sam free one afternoon this week?\n\nMegan", Time, seen: true);
        Add(2.5, "Megan Doyle", "megan@harbourlanecoffee.example", "Re: Sales playbook call",
            "Hi Eddie,\n\nThe second one works for us. See you then.\n\nMegan", Time, seen: true);
        Add(34, "Marcus Hale", "marcus@pipelinepartners.example", "Partners' day in London: can Sam join?",
            "Hi Sam,\n\nOur partners' day is next Thursday at our Farringdon office, 10:00 to 16:00. We'd like you to run the afternoon session on sales diagnostics. Lunch provided.\n\nBest,\nMarcus", Time);
        Add(100, "Fraser McLeod", "fraser@thistleanalytics.example", "Edinburgh kick-off: can we start after lunch?",
            "Hi Sam,\n\nHalf the team are travelling in that morning. Could the kick-off run from 13:30 instead of first thing?\n\nThanks,\nFraser", Time, seen: true);
        Add(140, "Leah Patel", "leah@greenwaysoftware.example", "Pipeline rebuild review: can we bring it forward?",
            "Hi Sam,\n\nCould we bring the phase 1 review forward to this week? Our board meets on the 10th.\n\nLeah", Time, seen: true);
        Add(200, "Northern Sales Network", "events@northernsales.example", "Speaker slot at the Northern Sales Summit",
            "Dear Sam,\n\nWe'd love you to give a 30-minute talk on fixing a leaky pipeline at the Northern Sales Summit in February. Could you let us know by the end of the month?\n\nNorthern Sales Network", Time, seen: true);
        Add(180, "Chloe Hart", "chloe@brightwaterlogistics.example", "Daniel's diary: January dates for the coaching programme",
            "Hi Eddie,\n\nDaniel's free on these Tuesday mornings in January: the 6th, 13th and 27th. Which suit Sam for the monthly sessions?\n\nChloe\nPA to Daniel Okafor", Time, seen: true);
        Add(70, "Lucy Grant", "lucy@sellingpodcast.example", "Podcast invite: Selling Without the Sleaze",
            "Hi Sam,\n\nI host Selling Without the Sleaze and would love you on as a guest in January. Recording takes an hour over Zoom. Any Wednesday afternoon works for us.\n\nLucy", Time, seen: true);
        // A long conversation to summarise: Brightwater's sales kick-off, between Daniel, Priya and Sam.
        Add(62, "Daniel Okafor", "daniel@brightwaterlogistics.example", "Sales kick-off: venue and date",
            "Hi all,\n\nWe can hold the team's sales kick-off on Tuesday the 13th or Thursday the 15th of January. Which day suits you? We need to confirm the room with Fieldhouse by Friday.\n\nDaniel", Time, seen: true);
        Add(50, "Priya Shah", "priya@mercersales.example", "Re: Sales kick-off: venue and date",
            "Thursday is better for us, as I'm running the Greenway session on the Tuesday. Could someone check Fieldhouse has a projector in the big room?\n\nPriya", Time, seen: true);
        Add(28, Sam, SamEmail, "Re: Sales kick-off: venue and date",
            "Agreed, let's go with Thursday the 15th. Can you also send me the team's Q4 numbers before the 8th?\n\nSam", Time, seen: true);
        Add(4, "Daniel Okafor", "daniel@brightwaterlogistics.example", "Re: Sales kick-off: venue and date",
            "Thursday is confirmed with Fieldhouse and the projector is booked. I still need the agenda for the invitations. Can you send it over by end of the day?\n\nDaniel", Time);
        Add(120, "Ruth Abbott", "ruth@kestrelprint.example", "Re: Quarterly review visit: agenda",
            "Hi Eddie,\n\nThe agenda looks good. Add the CRM adoption numbers, please. Steak at Hawksmoor afterwards suits me.\n\nRuth", Time, seen: true);
        Add(16, "Northern Sales Network", "events@northernsales.example", "Invitation: speaker briefing",
            "You have been invited to: Speaker briefing for the Northern Sales Summit.\nWhen: Tuesday 6 January, 16:00 to 16:30\nWhere: Online (link to follow)", Time);

        // Wanting money.
        Add(5, "Leah Patel", "leah@greenwaysoftware.example", "Query on invoice MSS-0138",
            "Hi Sam,\n\nBefore we pay MSS-0138, can you confirm the credit for the cancelled half-day workshop has been taken off?\n\nThanks,\nLeah", Money);
        Add(6, "Hannah Lowe", "hannah@loweandpartners.example", "Missing receipts for November",
            "Hi Eddie,\n\nI'm closing November for Mercer Sales Systems and I'm still missing receipts for a few card spends, including LNER, Trainline and the lunch at Dishoom. Could you send them over by Wednesday?\n\nHannah", Money);
        Add(76, "Fieldhouse Conference Centre", "accounts@fieldhouse.example", "Invoice FCC-1182 for room hire",
            "Dear Sam,\n\nPlease find attached our invoice FCC-1182 for the room hire on the 10th: £320.00, due in 30 days.\n\nFieldhouse Conference Centre", Money, seen: true,
            pdf: "Invoice-FCC-1182.pdf", pdfText: "Fieldhouse Conference Centre. Invoice FCC-1182. Room hire, main suite. Total £320.00. Due in 30 days.");
        Add(96, "Kestrel Print Group, accounts", "payables@kestrelprint.example", "Re: Invoice MSS-0136",
            "Hello,\n\nThank you for your reminder. MSS-0136 is approved and will go in our next payment run.\n\nAccounts Payable, Kestrel Print Group", Money, seen: true);
        Add(54, "Marcus Hale", "marcus@pipelinepartners.example", "Associate rate for Q1: need a decision by Friday",
            "Hi Sam,\n\nWe're setting associate rates for January to March. We can offer £675 a day for a guaranteed eight days, or stay at £650 with no minimum. I need your answer by Friday to put it in the plan.\n\nMarcus", Decide, flagged: true);
        Add(220, "Pipeline Partners LLP", "accounts@pipelinepartners.example", "Remittance advice: October associate days",
            "Remittance advice\n\nPaid today: £1,950.00 for three associate days in October.\n\nPipeline Partners LLP", Money, seen: true);

        // Decisions.
        Add(20, "Ollie Bennett", "ollie.bennett@hubspot-uk.example", "Your plan renews on the 15th: annual or monthly?",
            "Hi Sam,\n\nYour HubSpot Starter plan renews on the 15th. Annual saves 15% (£984 a year) against monthly (£82). Which would you like?\n\nOllie Bennett, Account Manager", Decide);

        // Family: the school, nursery, clubs and Grandma Jean.
        Add(8, "St Anne's Primary", "office@stannes.example", "Inset day reminder",
            "Dear parents,\n\nA reminder that school is closed to pupils for staff training later this week. After-school club will not run.\n\nSt Anne's Primary", Kids);
        Add(9, "Harrogate Swim School", "bookings@harrogateswim.example", "Ella's swimming: spring term places",
            "Hello,\n\nThe spring term of lessons starts on 8 January. Please confirm Ella's place by the end of the month to keep her weekly slot.", Kids, seen: true);
        Add(30, "Little Acorns Nursery", "hello@littleacorns.example", "Theo: Christmas party and nativity",
            "Dear families,\n\nOur Christmas party is next week at 10:00. Children can come dressed as their favourite animal. Please bring a plate of food to share (no nuts).\n\nLittle Acorns", Kids);
        Add(44, "Fairfax Academy", "office@fairfaxacademy.example", "Year 8 parents' evening: book your slots",
            "Dear parents and carers,\n\nYear 8 parents' evening is on the 10th from 16:30. Slots can be booked through the school app until Friday.\n\nFairfax Academy", Kids, seen: true);
        Add(70, "Jess Holloway", "jess.holloway@familymail.example", "Party invite: Maisie turns 7!",
            "Hi Sam and Alex,\n\nMaisie would love Isla to come to her party on Saturday the 13th, 14:00 to 16:00 at Funky Monkeys. Let me know if she can make it!\n\nJess", Kids);
        Add(100, "Harrogate Juniors FC", "secretary@harrogatejuniors.example", "Noah: subs for the spring half and the tournament",
            "Dear parents,\n\nSpring subs are £45 and the tournament entry is £10, both due by the 15th. The tournament is on Saturday at Hookstone Park, 10:00 start.\n\nHarrogate Juniors FC", Kids);
        Add(130, "Rainbow Ballet", "hello@rainbowballet.example", "Isla's ballet: show tickets",
            "Dear parents,\n\nTickets for the winter show are now on sale at £8 each. Costumes go home next week to be named.\n\nRainbow Ballet", Kids, seen: true);
        Add(192, "St Anne's Primary", "office@stannes.example", "Re: Isla's nativity costume",
            "Dear Eddie,\n\nIsla is a shepherd: a tea towel, a dressing gown and sandals will be perfect.\n\nSt Anne's Primary", Kids, seen: true);
        Add(120, "Jean Mercer", "jean.mercer@familymail.example", "Christmas plans and Cornwall",
            "Hello love,\n\nCan you tell Sam I'll have the children on the Wednesday as usual, and I'd love to know the Cornwall dates so I can sort the cat.\n\nMum x", Kids, seen: true);
        Add(240, "Fairfax Academy", "office@fairfaxacademy.example", "Ski trip: deposit due",
            "Dear parents and carers,\n\nThe Year 8 ski trip deposit of £150 is due by the 18th through the school app.\n\nFairfax Academy", Kids, seen: true);

        // Bookings, receipts, statements, invitations and newsletters.
        Add(26, "LNER", "tickets@lner.example", "Your booking is confirmed: York to Edinburgh",
            "Booking confirmed. Booking reference: LNR-88123.\n\nYork to Edinburgh Waverley, 09:05, Coach K seat 41.\nReturn: Edinburgh Waverley to York, 17:40.\nTotal paid: £112.60.\n\nYour e-tickets are in the LNER app.", Fyi, seen: true);
        Add(30, "Capital on Tap", "statements@capitalontap.example", "Your Mercer Sales Systems statement is ready",
            "Your monthly statement for the Mercer Sales Systems card is ready to view in the app. 14 transactions this month.", Fyi, seen: true);
        // Two receipts the morning sweep matches to card spends: Dishoom's for certain (amount, day and shop), the
        // order of books from a sender it can't tie to Waterstones, so it is left to check.
        Add(70, "Dishoom", "receipts@dishoom.example", "Your receipt from Dishoom",
            "Thank you for dining with us.\n\nTotal paid: £64.50 by card.\n\nYour receipt is attached.", Fyi, seen: true,
            pdf: "Receipt-DSH-20931.pdf", pdfText: "Dishoom. Receipt 20931. Lunch for 2. Total £64.50. Paid by card.");
        Add(20, "WS Online", "noreply@ws-online.example", "Your order confirmation",
            "Order WS-88214: 20 x paperback, for delivery to the Mercer Sales Systems office.\n\nOrder total: £86.40\n\nYour invoice is attached.", Fyi, seen: true,
            pdf: "Invoice-WS-88214.pdf", pdfText: "Invoice WS-88214. 20 x paperback. Total £86.40.");
        Add(60, "Hotel Indigo Manchester", "reservations@hotelindigo-mcr.example", "Reservation confirmed: 1 night",
            "Dear Mr Mercer,\n\nYour reservation is confirmed. Confirmation number 47821993.\nCheck-in from 15:00, check-out by 11:00. Quiet room requested.\n\nHotel Indigo Manchester", Fyi, seen: true);
        Add(58, "Hawksmoor Manchester", "bookings@hawksmoor-mcr.example", "Re: Table for two, Kestrel visit",
            "Dear Eddie,\n\nConfirmed: a table for two at 19:00 under Mercer on the day of Sam's visit. Reference HM-2210.\n\nHawksmoor Manchester", Fyi, seen: true);
        Add(90, "TransPennine Express", "tickets@tpexpress.example", "Your e-tickets: Leeds to Manchester Piccadilly",
            "Booking reference TPE-4471.\nLeeds to Manchester Piccadilly, 07:55. Return 17:10.\nYour tickets are attached in the app.", Fyi, seen: true);
        Add(4.5, "Zoom", "no-reply@zoom.example", "Meeting invitation: Brightwater coaching session",
            "Daniel Okafor is inviting you to a scheduled Zoom meeting.\n\nTopic: Brightwater coaching session\nJoin: https://zoom.us/j/5550100200\nMeeting ID: 555 010 0200", Fyi, seen: true);
        Add(12, "Leah Patel", "leah@greenwaysoftware.example", "Invitation: Greenway Software: pipeline rebuild review",
            "You have been invited to: Greenway Software: pipeline rebuild review\nWhen: tomorrow, 15:30 to 16:15\nJoin Zoom: https://zoom.us/j/5550100200", Fyi, seen: true);
        Add(110, "Sales Leadership Weekly", "newsletter@salesleadership.example", "Five questions that qualify a deal",
            "This week: five questions that qualify a deal, and why your pipeline stages lie.\n\nUnsubscribe | View in your browser", Fyi, seen: true);
        Add(130, "Zoom", "billing@zoom.example", "Your Zoom receipt",
            "Thank you for your payment of £15.99 for Zoom Pro (monthly).", Fyi, seen: true);
        Add(150, "LinkedIn", "billing@linkedin.example", "Your Sales Navigator receipt",
            "Thank you for your payment of £47.99 for Sales Navigator Core (monthly).", Fyi, seen: true);
        Add(260, "Pipeline Partners LLP", "news@pipelinepartners.example", "Partner newsletter: December",
            "News from Pipeline Partners: two new clients in fintech, the partners' day agenda, and associate timesheets due on the 25th.\n\nUnsubscribe", Fyi, seen: true);
        Add(300, "HubSpot", "updates@hubspot-uk.example", "What's new in HubSpot this month",
            "New: forecasting by pipeline stage, and better deal reports.\n\nUnsubscribe | View in your browser", Fyi, seen: true);
        Add(330, "The Sales Desk", "hello@thesalesdesk.example", "The Sales Desk: December",
            "Quarter-end is coming. Here's how to run a pipeline review that doesn't take all afternoon.\n\nUnsubscribe", Fyi, seen: true);

        // ---- Alex Mercer Books' office ----
        Add(2, Alex, AlexEmail, "Can you move my coffee with Helen?",
            "Hi Eddie,\n\nI can't get from Radio York to Bettys by ten. Can you move Helen to eleven, or to the afternoon?\n\nThanks,\nAlex", Time, flagged: true, box: Books, toMe: true);
        Add(3, "Tom Reid", "tom@reidbarker.example", "Audiobook offer: need Alex's decision by Friday",
            "Hi Alex,\n\nWe have two offers for the audio rights to The Salt Road. Northlight Audio offer £4,000 with you narrating; Sable Sound offer £5,500 with an actor. I need Alex's decision by Friday.\n\nTom", Decide, flagged: true, box: Books);
        Add(30, Alex, AlexEmail, "Re: Audiobook offer",
            "Eddie, can you put Tom's offer on the agenda for Monday's call? I want Sam's view on it.\n\nAlex", Decide, seen: true, box: Books, toMe: true);
        Add(90, "Helen Ward", "helen@larkspurpress.example", "Cover proofs for the paperback",
            "Hi Alex,\n\nAttached are two cover proofs for the paperback. We need you to pick A or B by the 10th for the catalogue.\n\nHelen", Decide, box: Books);
        Add(6, "Helen Ward", "helen@larkspurpress.example", "Re: Launch event: guest list and running order",
            "Hi Eddie,\n\nThe guest list is fine. Can we add ten minutes for Alex to read before the Q&A? I'll bring the books.\n\nHelen", Time, box: Books);
        Add(54, "Jordan Blake", "jordan@hudsonlanebooks.example", "US edition: call this week?",
            "Hi Alex,\n\nConfirming our call today at 10:00 my time (15:00 yours). I'd like to talk about the publication date and a cover for the US.\n\nJordan\nHudson Lane Books, New York", Time, box: Books);
        Add(72, Alex, AlexEmail, "Fwd: School visit request from Oakfield Primary",
            "Eddie, I'd like to do this one. Any Wednesday in February apart from half term. Can you reply?\n\nAlex\n\n---------- Forwarded message ----------\nFrom: Oakfield Primary\nWould Alex visit for World Book Day week? Two workshops and an assembly.",
            Time, box: Books, toMe: true);
        Add(120, "Kate Morris", "kate.morris@bbcradioyork.example", "Your interview: 09:00",
            "Hi Alex,\n\nYou're on at 09:00 for about fifteen minutes. Please be in studio by 08:45; parking is on Bootham Row.\n\nKate, Producer", Time, seen: true, box: Books);
        Add(170, "Larkspur Press publicity", "publicity@larkspurpress.example", "Launch week schedule: draft",
            "Hi Alex,\n\nHere's the draft for launch week: Radio York first, then launch night at Ripon Road Books, BBC Radio Leeds and the York signing. Could you let us know any clashes?\n\nLarkspur Publicity", Time, seen: true, box: Books);
        Add(300, "BBC Radio Leeds", "breakfast@bbcradioleeds.example", "Interview request: launch week",
            "Hello,\n\nWe'd love Alex on the breakfast show in launch week, about 08:15. Is she free?\n\nBBC Radio Leeds", Time, seen: true, box: Books);
        Add(200, "Ripon Road Books", "events@riponroadbooks.example", "Launch night: numbers and deposit",
            "Hi Alex,\n\n80 tickets sold for the launch. Could you pay the £150 deposit for the wine and room by the 5th?\n\nRipon Road Books", Money, seen: true, box: Books);
        Add(34, "Joanna Price", "jprice@kingsmeadacademy.example", "Thank you, and the invoice",
            "Dear Alex,\n\nThank you for a wonderful visit. I've passed AMB-0034 to our finance office; they pay within 30 days.\n\nJoanna Price, Librarian", Fyi, seen: true, box: Books);
        Add(26, "Larkspur Press royalties", "royalties@larkspurpress.example", "Royalty statement, period to 30 September",
            "Dear Alex,\n\nYour royalty statement for the period to 30 September is ready in the author portal. Payment of £1,862.40 has been made to Alex Mercer Books Ltd.\n\nLarkspur Press", Money, seen: true, box: Books);
        Add(30.5, "Capital on Tap", "statements@capitalontap.example", "Your Alex Mercer Books statement is ready",
            "Your monthly statement for the Alex Mercer Books card is ready to view in the app. 9 transactions this month.", Fyi, seen: true, box: Books);
        Add(48, "Instavolt", "receipts@instavolt.example", "Charging receipt",
            "Thanks for charging with us. 38.4 kWh at Wetherby services. Total £48.00.", Fyi, seen: true, box: Books);
        Add(145, "Graham Hollis", "graham@northdalebookfest.example", "Northdale Book Festival: your event details",
            "Dear Alex,\n\nYour talk is at 14:00 in the Town Hall, with signing straight after. The green room opens at 13:00.\n\nGraham Hollis, Programme Director", Fyi, seen: true, box: Books);
        Add(100, "Northdale Book Festival", "boxoffice@northdalebookfest.example", "Your festival pass and parking",
            "Your author pass is attached to this mail in the festival app. Parking: authors' entrance on Claypath.", Fyi, seen: true, box: Books);
        Add(130, "Tom Reid", "tom@reidbarker.example", "Festival season: invitations so far",
            "Hi Alex,\n\nThree spring festivals have asked so far: Northdale (headline), Ilkley Lit and Swaledale. No answers needed yet.\n\nTom", Fyi, seen: true, box: Books);
        Add(150, "Public Lending Right", "plr@plr.example", "Your PLR payment",
            "Your Public Lending Right payment of £312.18 has been made.", Fyi, seen: true, box: Books);
        Add(60, "Society of Authors", "news@societyofauthors.example", "Members' news: December",
            "Contracts clinic dates, the audiobook rights guide, and the awards shortlist.\n\nUnsubscribe", Fyi, seen: true, box: Books);
        Add(230, "Premier Inn", "bookings@premierinn.example", "Booking confirmation: London, 2 nights",
            "Your booking is confirmed: Premier Inn London King's Cross, 2 nights. Reference PI-55102. Total £236.00.", Fyi, seen: true, box: Books);
        Add(7, "The Writing Room", "lucy@sellingpodcast.example", "Recording link for the podcast",
            "Hi Alex,\n\nHere's the link for our recording on the 12th: https://zoom.us/j/5550100200\n\nSee you then!", Fyi, seen: true, box: Books);
        Add(40, Alex, AlexEmail, "Isla's party present",
            "Eddie, can you order something for Maisie's party on the 13th? About £15, she loves unicorns. Wrapped if possible.\n\nAlex", Kids, box: Books, toMe: true);
        Add(98, "St Anne's Primary", "office@stannes.example", "Nativity play: tickets",
            "Dear parents,\n\nEach family may have two tickets for the nativity. Reply to this mail to reserve yours.\n\nSt Anne's Primary", Kids, seen: true, box: Books);
        return list;
    }

    // What the assistant sent lately: three questions gone quiet (one from Alex's office), several answered, summaries
    // and receipts that asked nothing, and one too old to count.
    private static List<DemoSentMail> SentMail(DateTimeOffset now)
    {
        DemoSentMail S(string id, double daysAgo, string name, string address, string subject, string body, string box = SamMailbox) =>
            new(id, name, address, subject, body, now.AddHours(-daysAgo * 24)) { Mailbox = box };
        return
        [
            S("demo-sent-01", 5.1, "Daniel Okafor", "daniel@brightwaterlogistics.example", "Workshop day: final headcount and dietary needs",
                "Hi Daniel,\n\nCould you send me the final headcount for the Brightwater workshop, and any dietary needs? I'm ordering lunch this week.\n\nThanks,\nEddie\nPA to Sam Mercer"),
            S("demo-sent-02", 4.05, "Oakwood Dental", "reception@oakwooddental.example", "Noah's check-up: could we move it?",
                "Hello,\n\nCould Noah's check-up be moved to a Friday afternoon? Please let me know which dates you have.\n\nKind regards,\nEddie"),
            S("demo-sent-03", 1.1, "Megan Doyle", "megan@harbourlanecoffee.example", "Sales playbook call",
                "Hi Megan,\n\nSam could do any of these for a 30-minute call about the playbook. Which suits you best?\n\nEddie\nPA to Sam Mercer"),
            S("demo-sent-04", 6, "Hannah Lowe", "hannah@loweandpartners.example", "October receipts for Mercer Sales Systems",
                "Hi Hannah,\n\nHere are the receipts for October for Mercer Sales Systems, one PDF per spend.\n\nEddie"),
            S("demo-sent-05", 6.2, "Ruth Abbott", "ruth@kestrelprint.example", "Quarterly review visit: agenda",
                "Hi Ruth,\n\nHere's the agenda for Sam's visit. Could you let me know if you'd like anything added?\n\n1. Audit findings\n2. CRM adoption\n3. Q1 plan\n\nEddie"),
            S("demo-sent-06", 1, Sam, SamEmail, "Daily summary",
                "Hi Sam,\n\nDone: Manchester booked (trains, Hotel Indigo, Hawksmoor at 19:00). Edinburgh trains booked.\nComing up: Brightwater coaching today 11:00, Greenway review tomorrow 15:30.\nNeeds a decision: Pipeline Partners' Q1 rate (by Friday); HubSpot annual or monthly.\n\nEddie"),
            S("demo-sent-07", 4, Sam, SamEmail, "Daily summary: receipts and Kestrel",
                "Hi Sam,\n\nDone: receipts sent to Hannah, Kestrel chased.\nComing up: the Manchester visit next week.\nNeeds a decision: Northern Sales Summit talk (yes or no).\n\nEddie"),
            S("demo-sent-08", 3, "Marcus Hale", "marcus@pipelinepartners.example", "November associate days: timesheet",
                "Hi Marcus,\n\nAttached is Sam's timesheet for November: four associate days. The invoice follows from Xero.\n\nEddie"),
            S("demo-sent-09", 8, "Hawksmoor Manchester", "bookings@hawksmoor-mcr.example", "Table for two, Kestrel visit",
                "Hello,\n\nCould you book a table for two at 19:00 under Mercer on the day of Sam's visit? Please confirm.\n\nEddie"),
            S("demo-sent-10", 9, "St Anne's Primary", "office@stannes.example", "Isla's nativity costume",
                "Hello,\n\nCould you let us know what Isla needs for her nativity costume?\n\nThank you,\nEddie, for Sam and Alex Mercer"),
            S("demo-sent-11", 2, "Owen Fenwick", "owen@fenwickdental.example", "Discovery call tomorrow",
                "Hi Owen,\n\nSam's looking forward to the call at 11:30 tomorrow. He'll have a short list of questions about how your practices sell plans.\n\nEddie"),
            S("demo-sent-12", 7, Sam, SamEmail, "Agenda for Monday's call",
                "Hi Sam and Alex,\n\nAgenda for Monday:\n1. Done last week\n2. The week ahead: Manchester, the festival\n3. Decisions: audiobook offer, Q1 rate\n4. Money: Kestrel and Riverside overdue\n\nEddie"),
            S("demo-sent-13", 16, Sam, SamEmail, "Edinburgh hotel options",
                "Hi Sam,\n\nThree hotels near Haymarket for the Thistle workshop. Which one would you like?\n\nEddie"),
            S("demo-sent-14", 3.8, "Graham Hollis", "graham@northdalebookfest.example", "Northdale: tech sheet and parking pass",
                "Hi Graham,\n\nCould you send the tech sheet for Alex's talk, and confirm whether her parking pass covers the electric charge point?\n\nThanks,\nEddie\nfor Alex Mercer", BooksMailbox),
            S("demo-sent-15", 3, "Helen Ward", "helen@larkspurpress.example", "Launch event: guest list and running order",
                "Hi Helen,\n\nHere's the guest list and a running order for launch night. Could you check both?\n\nEddie\nfor Alex Mercer", BooksMailbox),
            S("demo-sent-16", 2, "Tom Reid", "tom@reidbarker.example", "Audiobook offer: Alex's questions",
                "Hi Tom,\n\nAlex would like to know if Sable Sound would let her approve the actor. Could you ask them?\n\nEddie", BooksMailbox),
            S("demo-sent-17", 5, "Joanna Price", "jprice@kingsmeadacademy.example", "Author visit: invoice AMB-0034",
                "Dear Joanna,\n\nThank you for having Alex. Attached is invoice AMB-0034 for the visit.\n\nKind regards,\nEddie\nfor Alex Mercer", BooksMailbox),
        ];
    }
}
