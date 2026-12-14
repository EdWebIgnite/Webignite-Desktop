# What may come later

Tools and ideas that were agreed as worth doing. The first list is built; what is still to come is under Looks and Later. When something is started, take it off this list and add it to [architecture.md](architecture.md) in the same PR.

## The browser rule

The app has no browser engine of its own, to stay small and light on memory. WebView2 is allowed for the web tools below that need a page drawn as a browser draws it, on these terms:

- It uses the WebView2 that Windows already has and keeps up to date. None is shipped with the app. A PC without it is told so, with where to get it, and the rest of the app carries on.
- It starts when one of those tools' windows opens and is shut down when the window closes. The Site crawler's is the one without a window: it starts when a JavaScript crawl starts and is shut down when that crawl ends. While open it costs roughly 200 to 400 MB in its own `msedgewebview2.exe` processes; closed, nothing.
- Nothing at start-up touches it. `WebView2Tests` checks on Windows that no WebView2 process is left after it is closed (`tools/Measure` runs on Linux, where there is no WebView2).
- Mail keeps its own light renderer. Nothing outside the web tools uses WebView2.
- The Browser and phone preview tool is one of the web tools: a window of its own under Tools, on the same terms. It is for looking at and testing sites, not a replacement for the PC's browser, so links elsewhere in the app still open in that.
- WebView2 is Windows only, so `tools/Snapshot` (which runs on Linux) needs a stand-in, as `IVideoTools` is for video.

How it is hosted (built in step 4): Microsoft's own small wrapper (`Microsoft.Web.WebView2`, only its `Core` library and loader, under 1 MB) drawing in a plain pane of the tool's window. A tool asks `services.NewBrowser()` for an `IWebEngine` and disposes it when its window closes; see Page to PDF or picture in [architecture.md](architecture.md). Avalonia's own `Avalonia.Controls.WebView` was looked at and left: it is free now, but the tools need the browser's developer tools (whole-page pictures, pretending to be a phone), which Microsoft's wrapper gives directly.

## Agreed, and built

Everything on the agreed list is built; the order and where each one lives is below. What was learnt along the way is in [architecture.md](architecture.md).

## Order to build them in

Web first, as that is most of the work; branding last. Each step is its own PR.

1. ~~Small web tools~~ Built: Web helpers, under Tools.
2. ~~DNS and mail record tool~~ Built: DNS records, under Tools.
3. ~~Site crawler, reading HTML only~~ Built: Site crawler, under Tools.
4. ~~WebView2 groundwork, with Save a web page as a PDF and Website screenshots~~ Built: Page to PDF or picture, under Tools.
5. ~~Responsive preview and Phone simulator~~ Built: Show as, in Page to PDF or picture. The device sizes were written from memory, not looked up, so correct any that are off in `Devices.All`.
6. ~~Site crawler for sites that need JavaScript~~ Built: a tick on the Site crawler page.
7. ~~Screen ruler~~ Built: Screen ruler, under Tools, and Ctrl+Alt+M from any program.
8. ~~Text snippets from any program~~ Built: Text snippets, under Computer, and Ctrl+Alt+T from any program. A snippet is picked from a small window (by name or code), not by typing its code straight into the other program: that would need a hook on every key typed on the PC, which was left out on purpose.
9. ~~Copy text from a picture~~ Built: Text from the screen, under Computer, and Ctrl+Alt+X from any program.
10. ~~Compare, then Duplicate file finder~~ Built: Compare and Duplicate files, under Computer and on Files' right-click.
11. ~~Palette builder~~ Built: the Palette and Contrast parts of the Colours tool.
12. ~~Favicon and app icon maker, then Logo export pack~~ Built: Logo pack and favicons, under Tools.
13. ~~Social image sizer~~ Built: Social images, under Tools.
14. ~~Brand sheet maker~~ Built: the Brand sheet card in Logos and brand sheet, using the palette from Colours.

## Looks

The app is getting more than one style to try side by side, so we can see what works. Colours and style are separate choices (Settings, Style), and Classic stays as it is.

- **Airy** covers the whole app: Classic's soft grey page (a white page was tried and was too bright), flat cards, soft boxes, light borderless toolbars, taller sidebar rows, and its own touches on Mail, writing a mail, the Projects list and board, and Chat. Every screen has been drawn in it and looked over. The client page's folding rows, Files' side list and rows, and Settings' side menu have had their own pass too. What's left is whatever shows up in daily use.
- **The menu is a choice too** (Settings, Look and feel, Menu): the tabs across the top with their ribbon, which a new install starts with, the side menu down the left, the dock along the bottom, or the tabs and the dock (`MenuPlaces` in Core). A Menu button that opened every page over the one on screen was taken out on 25 Nov 2026 as nobody used it; More (or Ctrl+M) opens that same menu.
- Still to build: **Compact** (dense, small corners, thin lines) and **Soft** (rounder, pill buttons, tinted panels).
- Later, if styles aren't enough: a density choice. The bar along the top is built.
- Small text sizes now have names every page uses, and Airy makes each a size bigger. Body text and headings are unchanged.

## Later

### A rewrite before others use it

Ignis is built for Webignite: Eddie and Jaco, one business, South African defaults, and names such as Eddie in the assistant instructions. Before it is offered to other people it needs a proper rewrite, not a rename: the Webignite names left in code, data paths, the pack id, update feed and connector id; the business-specific wording and defaults; and licences, sign-up and support (Task #90 is on hold). Decide then what carries over and what starts fresh.

The plans still being worked out with Eddie (moving off Xero and QuickBooks, the clean-up passes, the questions waiting) are in [handover.md](handover.md).

### Client portal

The first step being talked about is smaller: knowing when a client has opened a quote or invoice ("Viewed"), from an online copy on the sync server locked with a key after the `#` in the link (see [handover.md](handover.md)). The full portal below would build on that.

A page online for each quote and invoice, linked from the mail, where the client can read it, accept a quote, and pay an invoice with Pay now. It also says when the client opened it, which covers the email tracking that is pinned for now.

- Needs a small web service of ours to hold each page, as the app runs on the PC and can't be reached by clients. The page carries only that one document, behind a long random link, and expires.
- Accept on the page marks the quote accepted the same way Client accepted does now, and tells the person; nothing is approved or sent on the client's click alone beyond what Client accepted already does.
- Pay now goes through the payment provider already set up (PayFast), and the payment is matched back to the invoice.
- "Opened" comes from the page being visited, not a tracking picture in the mail, so it works when mail apps block pictures.
- Rules (what is shown, when a link expires, what a visit means) go in `Webignite.Core` with tests.

### WordPress connector

One list of every client site that runs WordPress, showing the version of core, each theme and each plugin, and what has an update waiting. Updates are applied from the list, one site or several at once, only on the person's own click.

- It talks to WordPress's own REST API (`/wp-json/wp/v2/plugins`, `/themes`) signed in with an application password, which WordPress makes per user under Users, Profile. No plugin of ours has to be installed on the site.
- The application password is a site login, so it belongs in the `site_logins` table through `services.Clients` and never travels to assistants, the connector or Xero.
- Rules (what counts as out of date, what may be updated together) go in `Webignite.Core/Web` with tests; the calls go in `Webignite.Services`.
- Premium plugins that update through their own licence servers (Elementor Pro and the like) may not show an update through the API; the list should say so instead of showing them as up to date.
- Worth adding at the same time: licence renewals for premium plugins and who pays for each.
