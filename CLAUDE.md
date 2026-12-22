# OreBrain (Site) - notes for Claude sessions

- **Stack:** ASP.NET Core 8 Razor Pages (net8.0), EF Core 8 + Identity, SQL Server. Root namespace `OreBrain`.
- **Git:** own repo, branch `main`, **no remote yet** - don't add one or push without Graham. Commit only your own paths.
- **Database:** `orebrain_dev` on the local default instance `.` (integrated security). Connection string is in
  `appsettings.Development.json` (no secret in it; Claude sessions see a private copy of %APPDATA%, so user-secrets
  written here would be invisible to Graham's own runs). Never put a connection string or secret in `appsettings.json`.
- **Migrations:** `dotnet tool restore`, then `dotnet dotnet-ef migrations add <Name> --context AppDbContext` here.
  The app also applies them at start-up (`Seeder.RunAsync`). Runtime plain-SQL tables (made on first use, like KG):
  PartnerEvents, PartnerVisits, UserWelcome, UserLastUsed, UserHistoryReset.
- **Run:** `dotnet run --no-launch-profile --urls http://localhost:5300` with `ASPNETCORE_ENVIRONMENT=Development`.
  **Start it only when Graham says to** (2026-12-18: "i tell you when to start each site"). Once he has, leave it running and give him
  the link; if a rebuild stops it, start it again.
  Port 5300 is not reserved; stop only a server you started. **No password on localhost:** `DevAutoLogin` in `appsettings.Development.json` signs this PC in as the Super admin
  (`Services/DevOwner.cs`, Development only); `/Account/Login?manual=1` still shows the sign-in page.
- **First admin:** on a fresh DB start-up creates `Seed:AdminEmail` (info@webdesignnorth.ca, Super since it is in Access:Super)
  and writes its password to `App_Data\first-admin-password.txt` (git-ignored). Change it and delete the file.
- **Noindex everywhere:** `<meta name="robots">` in `_Layout`, `X-Robots-Tag` on every response, robots.txt `Disallow: /`
  (all in Program.cs). Keep it until Graham says otherwise.
- **Server set-up** (2026-12-22, Graham: "Start the setup"): `..\Deploy\` = Production build + App_Data allow-list zip, `setup-orebrain-server.ps1` (IIS site/pool, self-signed https until the Cloudflare Origin Certificate, connection string into web.config), `restore-orebrain-db.sql` (NORTHERNSQL2022, db `orebrain`, login `orebrain_web`), README with Graham's steps. DNS untouched until go-live OK. Forwarded proto is trusted only from Cloudflare's IP ranges (Program.cs).
- **Data-protection keys:** `..\Keys` on this PC (never commit/publish/delete), `App_Data\keys` on IIS.
- **Where it came from:** copied (not linked) from `..\..\kirklandgold.com\Site\` on 2026-12-18. Full kept / modified /
  left-out list and TODOs: `..\Knowledge Base\2026-12-18-site-setup.md`. Script and class names keep KG's `kg-` /
  `Kg` prefixes for now (kg-ask.js, kg-track.js, `kg_view` cookie). `_todo\` holds parked code (not compiled).
- **Highlight sets** (2026-12-18): `Data/Highlights.cs` (HighlightSet / Property / Claim / Doc / View / SetAccess; `Outline` is
  `geography`, NetTopologySuite), `Services/HighlightSets.cs` (who sees which set, the `ob_set` switch cookie, `/set-docs/{id}`),
  Admin › Highlight sets (`Pages/Admin/Sets.cshtml`). Demo rows: `Data/Seed/highlight-sets.json`, loaded only into an empty table.
  Rules: Admins see all; others see granted sets (+ "everyone signed in" sets); **set documents need a grant, always**, and live in
  `App_Data\set-docs\{setId}\`. The set that is on replaces the site name, logo letters and colours in `_Layout`.
- **MLAS + map** (2026-12-18): `Services/Mlas.cs` (query code copied from KG's CampClaims) pulls tenure per property rule - MLAS client
  number + townships (own ground) or + near km (neighbours) - plus typed-in numbers (kept with no holder), into `MlasTenures`, and
  builds `HighlightProperty.Outline` (geography; outer rings CCW). Admin › Highlight sets › Refresh from MLAS (~1 min a set). Clients:
  Stardust Metal 400249, Orecap Invest 413247, Agnico Eagle 101233. `/map` = Leaflet 1.9.4 (`wwwroot/lib`, from KG) + OSM tiles +
  `/api/set/map` (names and outlines only, never holders). The parked `_todo/ClaimWatch.cs.txt` still needs KG's CampClaims - not wired.
- **Public geology layers** (2026-12-18): `Data/PublicLayers.cs` (GeoSource, OgsBedrock, OgsFault, MdiOccurrence; geography + spatial
  indexes), `Services/PublicGeo.cs` (loads from the GeologyOntario MapServer layers 57/54/46; serves `/api/geo/{bedrock|faults|mdi}?bbox&z`
  from memory with an STR-tree, simplified per zoom, tiny pieces dropped, gzip), Admin › Public map layers (`Pages/Admin/Layers`) to
  reload (~1-2 min for all three). /map draws them on a canvas under the set, with a layer switch, legend and popups that cite the source.
  Rock colour groups are simple keyword rules (`PublicGeo.GroupOf`) - the popup has the full OGS text.
- **Showings named after people** (2026-12-22, Graham): MDI names many showings after a person ("Angus Johnson", "M. Fishkin"). `Services/PersonNames.cs` spots initials + surname or a
  given name + surname (place words like Lake/Mines/Quarry/Bog keep a name; single surnames and companies are kept) and **clears Name / drops it from AllNames** on MDI load (PublicGeo) and once at every
  start-up (`ScrubAsync`, 1,792 rows the first time). Pages show "Named after a person" where a name is null (`/map` popup + list, 3D hover, ob-rank); the record id still links to the province.
  No MDI name was null before this, so null = a person. `App_Data/grading.json.gz` (Admins only) keeps old names until the next "Grade all the spots again".
- **Drill holes + assessment files** (2026-12-18): `DrillHoles` (172,630 collars, GeologyOntario layer 47) and `AssessmentFiles`
  (62,599 AFRI index records with work-area outlines, layer 50) - metadata only, **no PDFs downloaded**. Too many for memory, so
  `/api/geo/{drill|afri}` query SQL by box (lat/lon and bbox columns, indexed) and only when zoomed in (drill z>=10, afri z>=9).
  "Performed for" / company names that don't read as a business are shown as "an individual" (`PublicGeo.IsCompany`). The record API
  behind geologyontario.mines.gov.on.ca needs a subscription key - not used. Own labels that collide are stacked (`tidyLabels` in /map).
- **Public front page** (2026-12-18, plan §10): `Pages/Index.cshtml` (what it is, screenshot placeholders, contact buttons - nothing on how
  it's built), `/terms` (confidentiality, evaluation only, no scraping, NCS owns the platform - have a lawyer read it), `/contact` (saves an
  Enquiry, emails Smtp:To when mail is set up; honeypot + 1-minute cookie), Admin › Enquiries. Still noindex; the demo stays behind sign-in.
- **"Where to look" heat map, FIRST DRAFT** (2026-12-18): `Services/Prospect.cs`, KL–LL belt box only (-80.45..-79.45, 47.95..48.30), 250 m
  cells (46,190). Weights of evidence from six public layers (rock group, fault distance, contact distance, other MDI showings within 1 km,
  drill holes within 500 m, assessment-work overlap) trained on the 44 MDI gold mines/deposits; a held-out check is stored with the run.
  Tables ProspectRuns / ProspectCells (the "why" JSON per cell). Admin › Public map layers › Build the heat map (~40 s). /map layer "Where to
  look – FIRST DRAFT" = one PNG (`/api/geo/prospect/{id}.png`); a click calls `/api/geo/prospect/at`. Front-page shots in
  `wwwroot/assets/shots` were taken with the highlight-set panes hidden (public data only).
  **Cobalt Group cover is its own rock class** since run 3 (2026-12-20, `Prospect.RockClass`): younger rock on top of the Archean, none of the 44 deposits on it, weight -2.65; Archean
  sediments went from +0.37 to +1.48. The map's geology layer still shows one "Sedimentary (Precambrian)" colour. After any heat map build, rebuild the targets and deal lists too.
- **Report reading** (2026-12-18): a Claude Code job on Graham's Max plan, not a server worker and not the API: `Tools/ReadReports/README.md`.
  Writes JSON to `App_Data/reads`, loads `SourceDocs` / `SourcePages` / `Facts` (`Data/SourceFacts.cs`). Run `test1` = 20 reports read by Haiku and
  Sonnet, all `IsTest`: never show those to a visitor. Results and plan usage: `..\Knowledge Base\ai-read-cost-estimate.md` section 0.
- **Report PDFs in a pop-up** (2026-12-18, from KG): `wwwroot/assets/kg-pdfview.js` (signed-in pages, via `_Layout`) + `Services/ReportPdfs.cs`.
  **Cite a source with** `<a href="(record page)" data-report="42A01SE0034" data-page="12">` (`data-part="2"` = the report's second PDF), or
  `KGPdf.report(id, page, part)`. PDFs are looked up on the province's record page at the first click; since 2026-12-20 (Graham) the browser shows them
  **straight from the province's file host** at the cited page (`#page=`), never through our server (`/api/pdf` removed). Nothing is stored. `Facts.PageNo` = the first PDF's page (the reader downloads only that one).
- **3D ground** (2026-12-19): `/map/3d?p=<property>` ("3D view" in the /map side list). `Services/Terrain.cs` (`/api/3d/scene|ground|photo/{n}`), `Pages/Map/ThreeD.cshtml`,
  `wwwroot/assets/ob-3d.js` (three.js r128 from the same CDNs as KG). Any property with an outline, any UTM zone; the box comes from the property, or (2026-12-20) from `?box=w,s,e,n` drawn with "3D this area" on /map (`ob-box3d.js`) or a best target's "3D view" link, checked by `Terrain.ParseBox`: at most 10 km a side (the limit is in ob-box3d.js too), rounded to ~100 m so the same box reuses the cache.
  Ontario's LiDAR (else the 30 m DEM) and photos are fetched once and kept in `App_Data/terrain-cache` (git-ignored): **open each property once before a demo**, a first
  load takes 1-3 min. **The services answer black / empty instead of an error when asked for the wrong detail** (photos finer than 5, 7 or 40 m a pixel; LiDAR at
  10-14 m): the limits are in Terrain.cs. Hole paths are drawn only when the record has length, dip and bearing, never for underground holes. **Section** (2026-12-21, side panel): two clicks on the ground keep only a 100 m-1 km slice along the line (renderer clipping planes), seen from the side at ×1, with the ground line, an earth fill and a height grid in metres above sea level. `?cut=lon,lat,lon,lat&cw=<m>&mark=lon,lat,lon,lat` opens one; each best target has a "Section" link (`urlCut` in ob-targets.js: the block's long side + 0.95 km each end, 1 km wide, block in purple).
  "Where to look" tick (off at first) = the current `ProspectRun` over the ground, same colours and same click answer as /map; greyed out with a note where the run
  doesn't reach (today only the Kirkland Lake-Larder Lake belt). The colours and the card's wording are in both `ob-3d.js` and `Map/Index.cshtml`: change both.
  - **KG-style controls** (2026-12-21/22, all in `ob-3d.js` + `ThreeD.cshtml`, copied in behaviour from KG's `3d-viewer-full.html`, not linked): left-drag on the ground pans, right-drag or a drag on the dark space turns/tilts (never below side-on);
    wheel zooms toward the pointer (our own handler, the controls' wheel is blocked); `reanchor()` keeps the turn point on the ground at screen centre (`groundRay` steps the height grid, no triangle raycast).
    Compass (drag = turn/tilt, letter = face that way), zoom ± (Alt ± = depth), Fly around, side-panel View buttons (90/180/270/360, Side view), Ctrl/Shift + arrows.
    **Depth bar** (right strip): the surface picture as a sheet at that depth + cyan dots where holes cross it; never measured rock, say so. **Cuts bar** (top right): the Section tool moved here, with ‹ › step, Flip side, Clear, and the depth chip + Fade below.
    **Save picture** (PNG with compass, caption, sources) and **Copy link**: the address bar always holds the view (`cam=bearing,tilt,dist,x,y,z` scene m, `d`, `vex`, `look`, `heat`, `hv`, plus `cut`/`cw`/`mark`).
    **Hover labels** (`#ob3-tip`, from the throttled cursor check): hole name, year, company, path; mine name, status, metal. `/api/3d/scene` holes carry [7] CompanyHoleId, [8] Year, [9] `PublicGeo.Firms(Company)` for it (never a person).
    **Extras** (2026-12-22): Labels on/off (L), Ground see-through slider (`groundLook()` combines it with the depth bar's), keyboard box (?), **▶ Tour** (T): built from what is on the record
    for any ground (whole area, lie of the land, up to 4 named mines/deposits by rank, else the 2 best showings under a plain heading ("A recorded gold showing": MDI names showings after people), the deepest drawn hole, a turn round), each stop with its source; drag/scroll pauses it.
    **Roads and places** (2026-12-22, Show tick, on): Esri's Reference World_Transportation + World_Boundaries_and_Places *tiles* (fast, CORS-open; their `export` is too slow) stitched into one canvas, pinned to the ground by its own UVs (Newton-inverted `utm()` on a 24x24 grid), drawn on a copy of the ground with polygonOffset.
    Section labels: `tidy()` shows A/B/Target always, height labels only where they don't overlap; with a section on, `reanchor()` only counts ground inside the slice.
    The heat-map colour filter was renamed `unticked()`: it had the same name as the section's `cut` object, which broke "Where to look" in 3D.
- **Heat map "Geology only" switch** (2026-12-19; /map legend and the 3D side panel): rank from rock + fault + contact alone, worked out from the stored `Why` weights
  (`Prospect.GeoRanksAsync`, kept in memory), so no table and no rebuild: `?view=geo` on the png and on `/api/geo/prospect/at`. Only about 50 different scores, so big ties: no
  cell reaches the top 1% colour. **Top 0.1% band** (2026-12-21, `Pct >= 99.9`, near-black `#1c0010`; 60 squares in run 3, 40 of them within 1 km of a known gold mine): colour in `Prospect.Colour`, `Map/Index.cshtml` HEATKEY, `ThreeD.cshtml`. Clicking a band's name shows only that band (again = all), on /map and in 3D. On /map the Top 0.1% squares (`top` in `/api/geo/prospect`) get numbered badges until zoom 13, "All evidence" view only, so they can be found zoomed out: squares within 36 px on screen share one badge (regrouped each zoom), hover says what it is, a click zooms in; own pane under the property names; a legend line explains it (2026-12-22, Graham found the old overlapping rings unclear). Deals.cs works out the same rank for itself: keep the two alike.
- **"Geology + showings, no drilling" view** (2026-12-22, `?view=geos`, /map and 3D): rock + fault + contact + other showings within 1 km, from the stored weights (`GeoRanksAsync(db, run, showings: true)`); leaves out drilling and assessment work, because **all 60 Top 0.1% squares of "All evidence" have 50+ holes within 500 m** (it ranks drilled-out ground). 174 scores in run 3: its top 1% = the 100 squares tied best on all four (9 heavily drilled, 45 over 2 km from a known gold deposit); none reaches 0.1%. **Held-out check** (`Prospect.HoldOutAsync`, from the stored run, no rebuild): 20 random hidings of 13 of the 44 deposits, weights relearned each time, three mixes on the same splits; run 3: geology + showings 7.5/13 in the top 10%, 10.2 in the top 20% (median top 7%); all evidence 8.8 / 10.5 (top 4%); geology alone 3.3 / 8.9 (top 14%); chance 1.3 / 2.6. Worked out in the background at start-up (with both geology ranks); a click before it is ready gets "still being worked out", never a wait (`HoldOutNow`). Wording in `Map/Index.cshtml`, `ThreeD.cshtml`, `ob-3d.js`.
- **"Strong geology, little drilling" view** (2026-12-19; third choice beside it, `?view=gap`): top 20% on geology alone with no, or 1-9, recorded holes within 500 m (`Prospect.Gap`, from the
  stored drilling class; 4,566 + 3,143 of 46,190 cells in run 2). Drilling picks the cells, it never scores them. Colours and wording are in three places: `GapColour`, `Map/Index.cshtml`,
  `ThreeD.cshtml` / `ob-3d.js`. Never call it "undrilled": only holes on the public record count, and the ground may be held or closed.
- **Best targets, FIRST DRAFT** (2026-12-19; /map button "Show best targets", shows with the `gap` view only): `Services/Targets.cs` + `wwwroot/assets/ob-targets.js`, `/api/targets`. The purple squares (no recorded
  hole within 500 m) joined by touching sides into blocks of 4+ squares (144 in run 3), ranked for the set that is on: geology 40 (15 + 25 x share in the top 5%), size of dry land 30, nearness 30. Holders come from the
  holder map's file, so **build order: heat map, holder map, then Admin › Public map layers › Build the targets list** (~1 min; MLAS grid and Ontario's lakes read fresh). Kept in `App_Data/targets.json.gz` (no table);
  hidden when the heat map is newer. Starts from untested geology whoever holds it; the deal list starts from the hottest ground that could be got.
- **Deal filter, FIRST DRAFT** (2026-12-18): `Services/Deals.cs`, `Data/Deals.cs` (DealRuns / DealTargets), Admin › Public map layers › Build the deal
  list (~2-5 min, reads MLAS fresh; rebuild after the heat map and before any demo). Hot cells joined to holders, touching cells with one holder = one target;
  `/api/deals` ranks them for the set that is on (heat 30, geology alone 15, gettable 30, nearness 25). "Open" = the province's own staking-grid flag (MLAS
  layer 0), never a gap between claims. The "N km+ from the group" button has a slider (1-50 km, 2026-12-22), starting at the set's `far` rule; group distances are measured out to `Deals.GroupKmMax`. People are never named: MLAS layer 25 spells out persons and gives companies by number only. Holders with 300+ pieces are left out.
- **Property card** (2026-12-18): click a property in the /map side list. `Services/PropertyFacts.cs` (`/api/facts/property?name=`) + `wwwroot/assets/ob-facts.js`:
  facts from reports whose work area touches the outline, best gold first, each linked to its page. IsTest facts show in Development only; where both models read
  a page, Sonnet's is used. `App_Data/held-reports.txt` (git-ignored; reports marked owner-only in the Kirkland Gold project) is never shown, and without that
  file the card shows no reports. `Tools/ReadReports/list_nearest.py` uses the same file. **Headline values** (2026-12-19): low confidence never ranks; a lab's whole-sample (metallic screen) result goes first with every other figure and page beside it,
  from the hand-checked `Data/Seed/whole-sample-assays.json` (never from the word "metallic" in a reading: Baldwin's report misuses it); lab standards are dropped by the reader's note;
  other-project pages and unmarked standards are in `Data/Seed/card-exclusions.json`. Map stars: `Data/Seed/sample-spots.json` (Development only).
  **Checked values** (2026-12-19): `Data/Seed/checked-values.json` = each shown value read a second time off its page by an AI not told ours (`was` = the stored value, `value` = the correction); new readings
  show without the mark until checked. **Checked only, outside Development** (2026-12-22, Graham: "go ahead"): `PropertyFacts.CheckedOnly` (Production always; here `--Data:CheckedOnly=true` to preview)
  lets through only checked lines and whole-sample lines (from IsTest readings too), and hides AI summaries, hole lists and low-confidence lists; the card then says "second read matched" and "not NI 43-101".
  Same rule in Rank my property (shared `ReportsAsync`). Sludge is never shown. A checked entry's `show` replaces a name that names a person ("1940 Rice, shaft #2"). Figures a report only quotes from older work (note says quoted / from an older report) sort below its own lab results (`Quoted()`, "quoted from older work" on the card).
  `person` on a checked entry = the day a person read it off the page: the card then says "checked by a person" (reading list `..\Knowledge Base\2026-12-22-read-20-results.html`). List per property: `..\Knowledge Base\2026-12-22-checked-results-list.md`. A report touching an outline is not proof: results from holes whose provincial collar is > 25 m outside are dropped, reports with < 5% of their area on the ground go in a
  closed "only touch the edge" list, and the rest says "place not confirmed". Standards also hide as ordinary sample numbers (every 20th number, same value again and again): look for that in every new report.
- **/map side panel, no pop-ups on the map** (2026-12-22, Graham: hard to find and navigate): `wwwroot/assets/ob-panel.js`. Fixed head (set name, search box, tabs Properties · Ask · Targets ·
  Deals · Holders) over one scrolling body. **`L.Popup.prototype.openOn` is patched for `obMap` only**: every card (`L.popup().openOn`, `bindPopup`) opens in the panel's Details view
  (Back / Esc / `map.closePopup()` close it) with a blue ring on the spot; phones get a bottom sheet. Keep making cards the normal Leaflet way and they land there. "Also at this spot"
  (`also()` in `Map/Index.cshtml`) lists the other things under a map click; tag a card with `pop._obLayer = e.layer` (or `_obHeat`) so it isn't listed twice. Opening the Targets or
  Holders tab turns that layer on. Search = the set's properties (in the page) + `/api/find` (`Services/FindPlace.cs`: townships and MDI names, kept 6 h). The property card is
  `propCard()` + `obFacts(name, box)` (ob-facts.js no longer opens under the list row). The mine card (ob-showing.js, also used in 3D) is name, badge, three number tiles, ground, folding lists.
  **Layers panel** (same day, step 2): `wwwroot/assets/ob-layers.js`, a panel at the LEFT of the map (outside it) replacing Leaflet's layer list and the legend control. Groups Geology /
  Public records / Ownership / First drafts; each key shows under its tick only while on; a "zoom in" note while a layer is on but too far out (`minZoom`). Rows with an `id` remember the
  person's ticks (localStorage `ob-layers`; defaults faults, mines on, bedrock and drill holes off: bedrock colours read as heat bands under "Where to look", which starts on; claims set heat aside like bedrock and bring it back); who holds what, heat and deals are never remembered. « hides it (a "Layers" button on the map
  brings it back); phones get a drawer. It fires overlayadd/overlayremove/baselayerchange like Leaflet's control. The heat views and `#ob-heat-key` live inside the heat row's key.
  **3D page, same idea:** `#ob3-card` sits inside `.ob3-side` and fills it ("‹ Back" = the `.x` button), a bottom sheet on phones; `show()` in ob-3d.js sizes it to the panel.
  Loading = a thin bar along the top of the map (`.ob-busy`). Own property labels show the name before any "(...)"; colliding labels hide and the kept one says "+N" (`tidyLabels`), pointing at the ground shows its own.
- **Published results on the card** (2026-12-22): `Data/Seed/known-results.json` (hand-checked figures off their pages: lab intervals, historic estimates, by lat/lon) + `Services/KnownResults.cs`; the card shows them first as "on this ground" (inside the outline) or "Next door" (within 3 km, said not to be this ground). **"On the ground" = `HighlightProperties.Outline`, never claim outlines:** leases can have no outline in MlasTenures (Thierry: 27 of 206).
- **Ask the Brain, the free half** (2026-12-19): box in the Ask tab of the /map side panel. `Services/AskBrain.cs` (`GET /api/ask?q=`, DataRoom) + `wwwroot/assets/ob-ask.js`. Plain rules, no AI, no cost:
  reads a question into filters (metal, distance + place, township / district / named showing, years, length, company, never drilled, due) and searches MDI, DrillHoles, AssessmentFiles, the deal list, the
  set's own claims and gold assays in `Facts` (never IsTest, never held reports). **Every answer shows how it was read and which words were not used; a "not" it can't handle gets no answer.** Keep that.
  "Never drilled" = no recorded collar within 500 m. Word lists and collars load at start-up, kept 6 h. SQL Server here has no full-text search. People: `PublicGeo.Firms` keeps only the company part of a name
  ("R Smith / Newfield Mines Ltd"); use it, not `IsCompany`, when showing one. The AI half (plain-words answers) waits for Graham's OK: `..\Knowledge Base\2026-12-19-ask-the-brain.md`.
- **Who holds what** (2026-12-19): /map button "Show who holds what" (or `/map?who=1`). `Services/Holders.cs` + `wwwroot/assets/ob-claims.js`: all Ontario tenure (MLAS, ~435,000
  pieces) grouped by client number, each holder's touching ground one block. Kept in `App_Data/claim-holders.json.gz` (git-ignored, no table): a new server needs one build, Admin › Public map layers ›
  Build the holder map (~4 min; rebuild before a demo). Names come by position: layer 25 (numbers) and the claims layer (names) list holders in the same order; a company with only patents or leases shows as
  "Company no. N". People are never named. Joint ground goes to the largest share. A click asks MLAS live (`/api/geo/holders/at`). Turning it on sets aside the geology, faults and dots and puts satellite under.
- **Claims now live on /map** (2026-12-22 later, Graham: "one with filters and toggles", "click claim groups", holder table "as side tab"): `/claims` redirects to `/map?who=1`
  (the old page and `ob-claims-page.js/.css` were deleted the same day; `Pages/Claims/Index.cshtml` is only the redirect). `wwwroot/assets/ob-claims.js` = the Claims row in the Layers panel, filters under it
  (`ob-who-co/num/priv/due/open`: companies, by-number companies, private, only holders with claims due in 6 months, likely open ground from `/api/claims/open`); the Holders tab has search,
  a tick per holder, All on/off and the folded all-Ontario table; a click on a group opens its card in the side panel (holder, group ha, Ontario totals, live claims at the spot, Rank links).
  The set's own ground keeps /map's own dark/gold labels (the red /claims labels are gone). **Roads and places** row (on by default): Esri Reference World_Transportation +
  World_Boundaries_and_Places tiles in pane `roads` (z 630). ob-layers' saved ticks are now `{on, known}` so a new row starts at its own default.
  **Other sets' ground on the claims layer** (Graham: "Highlight Eby-Otto"): `/api/set/others` (HighlightSets.cs) = own (not neighbour) outlines of every set this login may open except the one that is on,
  same rule as the set switch, so an Ore Group-only login never sees Kirkland Gold's ground. Cyan glow + "name · set" label, a tick per set (`#ob-who-sets`), never clickable.
  Panel order: Where you are, First drafts, Geology, Public records, Ownership. **"Where to look" starts ticked** (Graham asked where the Top 1/5/10% were; not remembered), and a row's
  `offNote` shows while it is off ("Tick to see the Top 0.1% to 40% colours...").
- **Claims page** (2026-12-22, Graham: "a claim list just like kirklandgold.com"; Site 9ca030d; replaced by the line above): `/claims` ("Claims" in the top menu, DataRoom). `Pages/Claims/Index.cshtml` + `wwwroot/assets/ob-claims-page.js/.css`,
  its own Leaflet map like KG's /kirkland-lake-claims. Uses the holder map's APIs (no new data file): every holder ticked on/off, the set's own ground always on top in red (no untick), a sortable all-Ontario
  holder table (claims, leases, patents, ha, due in 6 months). Open ground = `Services/OpenGround.cs` `/api/claims/open`: grid cells MLAS layer 0 marks Available, live, only for a view up to ~0.55 x 0.40 deg, kept 30 min, by township (layer 14).
- **Grading table, FIRST DRAFT** (2026-12-20; Admin › Grading table, Admins only: the method is not for clients): `Services/Grading.cs`, `Pages/Admin/Grading`, `wwwroot/assets/ob-grading.js`. Every metal showing in MDI (five metal
  families; no quarries or producing mines) scored out of 100, A-E. Criteria, standard weights, levels in words and the host-rock table: `Data/Seed/grading-table.json` (**the levels themselves are in Grading.cs: change both**).
  "Grade all the spots again" (~4 min) measures into `App_Data/grading.json.gz`; weights apply on reading, no rebuild. Saved weights: `App_Data/grading-weights.json` + `-history.jsonl`. Needs the holder map first.
  **No holder on our map is not free ground** (Potter Mine: MDI point just off the patent, on private land with mining rights), so unheld spots are checked on the staking grid. Cobalt cover rule = `Prospect.RockClass`: keep alike.
  - **Grade and width line** (2026-12-20, weight 20): `Services/GradeWidth.cs` takes the best gold interval per drill hole from the AI-read Facts (all IsTest, unverified) where the hole name matches a provincial collar of the same report; gram-metres (g/t x length along hole), samples cut to 31.1 g/t, touching samples of 0.5 g/t+ joined, printed averages used only where samples weren't read; drops low confidence, lab standards, card exclusions, held reports, and anything noted rechecked/concentrate/sludge/quoted. Spots with nothing read leave the line out of their total (value -1), so they are neither helped nor hurt. Covers only ~53 gold spots in the Kirkland Lake belt today. Uses the PropertyFacts rules (made `internal` there to share them).
  - Checked by eye 2026-12-20: the top 10 graded spots (Minto, Bear Lake, McGarry, AK Zone, Cheminis, Omega, Fernland, Swastika, Sheldon-Larder, Swansea) all match their report pages. Traps seen: OCR text layers drop digits (Minto p.115 "8.57" read as ".1"), so check the image, not the text; Swastika's Table V types 0.020 where a hand note and the log say 0.20; McGarry's hole starts underground (1850-ft level).
  - **Potential / Practical and the look-back test** (2026-12-21): criteria with `"score": "practical"` (room, gettable) make the Practical score, the rest Potential; `by=` sorts the list. Each spot also has `Then` = its lines as of `Grading.LookYear` (2000): holes/reports dated before it, camps known then (never-drilled deposits count as known). Later discoveries = Deposit/Prospect first drilled >= 2000, against Occurrences not drilled before 2000. First result: 128 found among 4,439; Potential put 16% in its top 10% (chance 10%), AUC 58%; camp 62, cluster 61, rock 53, contact 52, fault 45; base metals 38% (worse than chance). Cluster and rock map are undated (small leak).
- **Short-listed areas** (2026-12-22, /map "First drafts", **Admins only**): `Services/ShortList.cs` (`/api/shortlist`, Admin policy) + `wwwroot/assets/ob-shortlist.js` (loaded only for Admins). The two area short lists (C1-C15 rich camps, `rank_areas.py`; H1-H15 strong geology with little recorded work, `rank_hidden.py`, with `score_words.py`'s word-search rank) from `Data/Seed/short-list-areas.json`; rebuild it with `Tools/ReadReports/make_shortlist_layer.py` after a new list. Outline = hull of the assessment work areas' middles in the townships, padded 1.5 km (not a township line). Showing names that name a person are replaced on serving.
- **Rank my property, FIRST DRAFT** (2026-12-22, Graham: "Build it"): `/map/rank` (nav "Rank a property", DataRoom), `Pages/Map/Rank.cshtml` + `wwwroot/assets/ob-rank.js/.css`, `Services/RankProperty.cs` (`GET /api/rank?q=&r=km`).
  Type claim numbers (LEA-/PAT-/MLO- for the others; up to 60, within ~40 km of each other) or a lat/long (a 0.5-5 km circle); `?q=` makes a report a link. Public data only, no AI, no cost; never a client's documents, so it is the same under every set.
  Tenure + holders asked live from MLAS (`Holders.PiecesAsync`, shared with `/api/geo/holders/at`; layer 25 is asked by id in chunks, because a box over it answers an error once it holds a few hundred rows). 20-60 s a report (MLAS).
  **The rating** = the best place on the grading table (`Grading.Places`, the Admin list's own ranking with no filter) among graded MDI records on the ground, else within 1 km (said so); letter, score, place of ~8,800 and the record's reasons in words, **never the weights**.
  Plus bedrock shares and nearest fault (SQL geography), MDI within 5 km, drill holes on / within 1 km, AFRI work areas, read results via `PropertyFacts.ReportsAsync` (the card's rules, shared), heat-map squares where the run reaches, and plain "in its favour / against" rules over those facts.
  Prints to PDF from the browser. Not done: a geologist's review of the rating, AI reading on demand.
  - **Added the same day:** `Grading.GeologyAsync` = the four lines that need no showing (camp, rock, fault, contact; Build's own rules and weights) at the centre + up to 48 grid points, best point per metal family against
    the same four lines of every graded record of that family ("geology beats N%"); headline for ground with no graded record (no letter), table under Geology always. Reports cached 30 min by query (`RankProperty.Cache`, in memory).
    Ways in: right-click on /map (`ob-rank-link.js`, from `_Layout`), "Rank it" / "Rank 1 km round this spot" in the claim card on /map (`ob-claims.js`).
  - **Admin-only until opened** (2026-12-22, until a geologist has reviewed the grading): `RankProperty.Allowed` = Admin, or DataRoom once an Admin presses "Open it to partners" on /map/rank (`POST /map/rank/access`, `App_Data/rank-access.json` + `-history.jsonl`; no file = Admin-only). It gates the page, `/api/rank`, the nav link and the Rank links (`window.obRankOK`, set in `_Layout`).
- Later PDFs of a report ("{id}-2", "-3" SourceDocs) sit on their base report's work area: PropertyFacts adds them as reports of their own
  (`PropertyFacts.Base`), the card links them as "part N" (ob-facts.js `cite`, `data-part`). Licence labels are © King's Printer for Ontario with
  the ministry's terms (not the Open Government Licence; AFRI states none, MLAS not checked): `PublicGeo.Crown`.
