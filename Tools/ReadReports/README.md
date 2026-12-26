# Reading reports on the Max plan (a Claude Code job, not a server worker)

Ask Claude Code in this repo: "read the next batch of reports with Tools/ReadReports, run `<name>`, model haiku". Steps:
1. PDFs go in `App_Data/<folder>` (never in git). `fetch_sample.py` is how the 20 test files were picked and downloaded; go gently on the province's site.
   `fetch_list.py <list.csv> <folder> <pages.csv>` downloads a list Graham has approved (he says yes to each download batch).
2. `python upright.py <pdfs> <new folder>` first: Haiku skips sideways pages and calls them faint. It needs Tesseract (installed, free). It misses handwritten
   sheets, so if a report's `problem_pages` say rotated, turn those pages and read them again.
   `python split_big.py <pdf> <folder>` for files over 100 MB: the reader cannot open them. Page numbers stay the same.
   Then `python make_batches.py <pdfs> App_Data/reads/<run>/<model>` lists what is unread, ~55 pages a batch. Stopping and restarting is safe.
3. One helper agent per batch (13 at a time worked), told to follow `PROMPT.md`, with the folder, files and page counts, output folder and model label.
4. `python fix_pages.py <reads> <pdfs> --write` first: it corrects wrong page numbers from the PDF text (375 of 5,713 testable assays in set 2). Then
   `python load_reads.py App_Data/reads/<run>/<model> --run <run> --model <model>` loads SourceDocs / SourcePages / Facts (IsTest unless `--live`).
5. `python compare.py <folder A> <folder B> -v` shows where two readers disagree; settle those on the page itself.
Check the plan's weekly % before and after, and stop well short of the limit: it is shared with all of Graham's other Claude work.

**Known limit (2026-12-18):** Haiku puts values on the wrong row when typed assay columns drift, and the prompt does not cure it. Re-read drill logs that
have gold values, and poor scans, with Sonnet before using them.

**Also seen in the 1,379-page run:** clean typed pages were right (35 of 35 checked). Handwritten assay sheets were not (29 of 34 values right, some at the wrong
depth). Sonnet on the same sheets got 78 of 80, so use Sonnet there, and have a person check high grades: both models misread the same 7.08% copper as 3.08%. Big lab certificates (thousands of results) come back as a summary only: they are scans with no text, so they need a separate table step.

**Seen in the 10,000-page set (2026-12-19):** (1) some French-style reports print decimal commas ("1,61" = 1.61): never strip the comma as a thousands mark.
(2) 20000004135 prints "Au (g/t)" over a column that is really ppb (its certificate is ~1000 times lower); flagged low with UNIT DOUBT. Check high whole-number g/t
columns against the certificate before showing them. (3) Some PDFs are bundles: the real pages are attachments (20000014031-2, 20000008937). (4) Files over 100 MB: split_big.py.
For big sets, use one helper agent per ~20 batches, each running 4 readers at a time.

**Second pass with Sonnet (2026-12-19, run `drill1`):** cut the chosen pages (gold >= 1 g/t, unsure 0.34-1 g/t, handwritten, faint, sideways) out of the reports into small PDFs,
about 60 pages a reader, then map the page numbers back. No wrong page numbers in 2,440 testable values. Turn upside-down pages by 180 degrees first and look at a contact sheet.
`load_reads.py` now stores "2,47" as 2.47 and keeps the printed form in the note. Don't drop results because the note says "QC check": real samples carry lab checks
(a 740 g/t sample was nearly hidden that way); drop only standards and blanks.

**Sonnet second pass on 500 hard pages (2026-12-19, run `belt2`, model `sonnet`):** scripts `App_Data/belt-read/pick2.py` (scores problem_pages) and `build2.py` (finds each page's
upright direction by reading it four ways with Tesseract: 188 of 500 were still turned after upright.py). Page list: `Knowledge Base/data/belt-pass2-pages.csv`. Lessons: fill `pages_total`
before loading, or the loader refuses every fact in the file; a form's printed heading can be wrong (32D04SE0055 prints Ozs. Ag. but the geologist wrote ozs Au: noted METAL DOUBT);
the same sheet is often filed twice in one report, and the reader records it once.

**Missing units and the upside-down test (2026-12-19):** 1,193 gold values had no unit on their page; the unit was stated elsewhere in the same report (`App_Data/belt-read/fill_units.py`, one checked
rule a report, reason in each note). 89 stay without one: never guess. After `upright.py`, run `upright4.py` on the files about to be read: it catches poor scans the first test misses.

**Third set, 10,077 pages (2026-12-19):** both passes took about 3 points of the weekly meter. (1) **Digital tables need no AI:** 20000008726-4/-5/-6 hold 9,574 Gold Fields core assays as text; Haiku skipped most and
misread some (0.95 as 1.95). `App_Data/belt-read/goldfields_table.py` reads them exactly. Check for a text layer before a second pass. (2) `upright.py` can turn a good page wrong (20000008726-5 p. 168, the best hole in the
file); `upright4.py` put it back. (3) For small print, give Sonnet enlarged quarter-page tiles (`App_Data/belt-read/build3.py`). (4) `load_reads.py` now stores gold units in the spellings the site knows when the unit
says per ton / tonne. (5) Marked low so they don't rank: 32D04SE2019 p. 23 (2448 "ppm" is ppb) and hand-sorted 1937 ore (10 and 17 oz from 1-ton lots).

## Ontario surveys layer, step 1 (2026-12-24/25, free, no AI)
Graham: "If the information is in the assessment credits its public so put in the ontario laywers. Allow clients to add thier own data. Start with step 1."
- First the Kirkland Lake belt PDFs (`App_Data/reports-belt`, 4,352 files) were added to `text.db` (`index_text.py`): now 61,598 reports, 3.9 M pages. An index `ix_pageinfo_file_page` was added to text.db (page look-ups by file + page were full scans).
- `find_surveys.py <text.db> <out.jsonl> [--workers 8] [--only id,id]`: regex pass over every page (~20 min, 8-10 workers). One row per report and survey kind; kinds from the province's work-type codes (`CODES`) plus words in the text (`K`).
  Each row: instruments, contractors, line / station spacing (m, printed text kept; feet converted), line-km, line direction, grid tie (quote centred on a UTM point near baseline / tie line / 0+00 / picket words), reading-table pages (15+ station tokens or UTM pairs and 60+ numbers), map pages, digital data mentioned, evidence pages; every value with file + page.
  Found only in the text (province doesn't list it) = kept only with signs of the work (spacing, line-km, reading pages, map pages + instrument, or 25+ mentions): history sections naming older surveys otherwise flood in (first try: 5,316 text-only EM rows, mostly mentions).
- `load_surveys.py <jsonl> --run surveys1` → table OntarioSurveys (replaces that run). Never loads a report on `App_Data/held-reports.txt`; refuses without the file.
- **Check on Eby-Otto (28 filed survey reports):** 27 found (the 28th, 20000005962, is a held report, not on disk) with the right kinds: 1995 MaxMin (50 m lines, 25 m stations, 17.3 line-km) + Envi-Mag, 2022 drone mag (25 m lines, 684 line-km), 2022 IP (IPR-12, 150 m lines), 2015 IP (Elrec Pro) + GSM-19 mag.
  Still wrong sometimes: newer reports that describe the old MaxMin survey with its line-km get an extra text-only EM row; spacing found on a page is given to every kind named on that page.
- **Run surveys1 (2026-12-25, loaded):** 55,795 surveys in 27,053 of 61,598 reports (listed + text 39,358, listed only 3,860, text only 12,577). Magnetics 14,921, EM 9,859, VLF 7,675, cut grid 5,606, airborne mag 3,446, IP 3,358, airborne EM 2,422, soil/till 2,327 ...
  Found: instrument 32,926, contractor 27,630, line spacing 15,159, station spacing 14,713, line-km 17,582, map pages 36,210, digital data mentioned 9,701, reading-table pages 6,156 (2,878 with UTM points), grid tie 645 (tie words narrowed to baseline / tie line / grid origin / 0+00 / picket: "located at" caught drill targets). Only 143 reports have both reading pages and a grid tie: step 2 starts there and with the 2,878 UTM tables.
  Sample of 5 grid ties: 2 clear (20000002404 p.8 baseline start point, 20000015023 p.9 grid station with UTM), 2 usable (station lists with UTM), 1 wrong (a property centre).

### Ontario surveys, step 2: survey pictures from readings in the reports (2026-12-25, Graham: "Start step 2", "Run this for 12 hours if you need to")
Free, no AI. Readings already printed in filed reports become gridded pictures on /map (Surveys › "Survey pictures from filed reports", **Admins only until checked**).
- `extract_readings.py <text.db> <surveys.jsonl> <out>`: magnetics printed in tables with UTM points (a row = easting next to northing, value = first number 40,000-70,000 nT after it; page needs 20+ rows, median 50,000-62,000, spread < 6,000, values not only climbing = not a fiducial column). -> `<out>/<id>.csv`, `index.jsonl`.
- `map_readings.py`: magnetics **posted on vector plan maps** (most modern reports): UTM tick labels fitted to page x/y (north up, same scale both ways), every number 40,000-70,000 at an angle 15+ of them share (values are written along their survey line: level, sideways or slanted; contour labels are at every angle and whole 50s), legend columns dropped. -> `<id>-map.csv`, `index-maps.jsonl`. A watchdog stops after 5 min with nothing finishing (20000014423, 20000018015 hold map pages pymupdf takes hours over).
- `extract_vlf.py`: VLF-EM tables with UTM: the first signed column after the coordinates (-150..150, both signs, not climbing) on a page that names VLF columns (or follows one with the same row length); its heading kept when it lines up. -> `<id>-vlf.csv`, `index-vlf.jsonl`.
- `readings_place.py` (shared): datum + zone per page (what the page says, else an earlier page of the file, else the report), NAD 27 shifted to NAD 83 with pyproj, into the work area's zone; points outside the work-area box + ~4 km dropped as misreads; repeats averaged. A survey needs 80%+ of its spots inside and 300+ of them.
- Pictures: Admin `POST /api/surveys/pictures/build[?folder=]` (Services/OntarioSurveys.cs, ~1 min) reads the three indexes from `D:\OreBrain-reports\ontario\surveys\readings`, drops readings with < 3 others within 150 m, splits a report's separate grids (> ~1 km apart), drops parts under 300 readings / under 150 m across / the same readings twice (a report filed twice), and grids each with `SetData.Grid` (`smooth: .3, maxRad: 250`: lines up to ~250 m apart are bridged; clients' own uploads keep the old 120 m and no smoothing). A report read both ways keeps its table. Out: `App_Data/ontario-surveys/{key}.png` + `index.json` (git-ignored: **copy the folder to the server**, it has no D: readings).
- Check: the card has **Matches the report / Wrong** (Admin, `POST /api/surveys/pictures/{key}/check?ok=&note=`, `checked.json` + `-history.jsonl`); wrong ones leave the map. Keys can change on a rebuild if a report's grids split differently.
- **Run 2026-12-25:** tables 37 reports, maps 175, VLF 11 -> **291 pictures, 477,193 readings** (magnetics: 176 from maps, 106 from tables; VLF 9). By eye: ~25 pictures against their report pages; the map-read ones match their colour maps (shapes, highs and lows), and maps that print only posted values (no colour map) now get a picture too (e.g. 20000004496, 20000006504). Fixed on the way: airborne EM anomaly lists read as nT (fiducials), a report filed twice, NAD 27 pages in a NAD 83 report (20000002847), stray misread points, sideways-written values (20000014594 was misplaced before), 200 m line gaps (20000006296). Known limits: coarse where a map posts only some stations (20000003909), gaps between neighbouring grids can be filled in (20000003003), a bad-OCR table still makes clumps (20000002075).
- On or within 3 km of client ground: Kirkland West (20000001898, 20000006460, 20000014155), McGarry (20000004548, 20000007271, 20000013969), Shining Tree (20000002075: the bad-OCR one), Shebandowan (20000019698 mag + VLF), Eby-Otto (20000015166).
- Not done free: soil / rock gold (295 reports have a gold column beside UTM points on 2,386 pages, list in `D:\OreBrain-reports\ontario\surveys\soil-au-pages.json`; columns move too much to read without AI, and a wrong column would show copper as gold), IP (pseudo-sections, not plan readings), local-grid tables without UTM, scanned maps. All step 3 (AI) candidates.

### Ontario surveys, step 3 trial (2026-12-25, Haiku)
`step3_render.py <picks.json> <out>` makes page images (gold tables: full + two halves + text layer; maps: full + 8 edge strips with a ruler in page thousandths);
readers follow `PROMPT_GOLD.md` / `PROMPT_MAPS.md` in `D:\OreBrain-reports\ontario\surveys\trial3`; `step3_check.py <trial>` checks rows against the text layer
(coordinates, gold values in row order) and places them against the work area; map labels are fitted to the ruler. Results and the decision: `Knowledge Base\2026-12-25-surveys-step3-estimate.md` (gold tables work; scanned maps almost never print UTM).

### Ontario surveys, step 3 full gold run (2026-12-25, Graham: "Run the gold read")
Run folder `D:\OreBrain-reports\ontario\surveys\gold1` (`STATE.md` there = how it was run). Readers follow `AGENT.md` (pages) or `AGENT_SHARP.md` (four sharper strips for pages
left empty as too small). Then `python step3_check.py D:/OreBrain-reports/ontario/surveys/gold1 out` and
`python step3_gold_build.py ../../App_Data/ontario-surveys/gold-samples.json D:/OreBrain-reports/ontario/surveys/trial3:out_gold D:/OreBrain-reports/ontario/surveys/gold1:out`
(held reports skipped; datum/zone per page, carried down; unit rules and the hand `SKIP` list are in the script, with the page that taught each one).
Served by `/api/surveys/gold` (Admin only; drill core / RC chips dropped) and drawn by `ob-surveys.js`. Results: `Knowledge Base\2026-12-25-surveys-step3-estimate.md`, last section.
**Top-20 check** (2026-12-25, Graham: "Check the top 20 gold values by eye"): the 20 highest values compared with the page *picture* (not the text layer): all 20 match in value, unit,
sample and spot. One was the same channel sample printed twice in one report ("09MNS157" in a highlights table, "9157" on the full sheet): the builder now drops such repeats
(same report and gold, within ~15 m, names alike) = 221 rows, 86,513 -> 86,292. 20000004325-2 p44/45 print no datum: placed NAD 27 as the report's other tables say (NAD 83 would put them
~217 m south; the claim map is NAD 83, so this one is uncertain). Checked rows carry the day in column 12 (`CHECKED` in the script) and their card says so.

### Ontario surveys, step 4: the reports' own maps placed on the ground (2026-12-25, Graham: "Start placing maps"; free, no AI)
`python map_pictures.py pick D:/OreBrain-reports/ontario/text.db D:/OreBrain-reports/ontario/surveys/maps/picks.jsonl` (~7 min): pages with survey words and 2+ whole-50 eastings and northings
= **12,990 pages in 2,987 files**. Then `python map_pictures.py make <text.db> <picks.jsonl> ../../App_Data/ontario-surveys/maps --workers 6` (resumable: pages already in index.jsonl are skipped):
robust tick fit (labels that are whole 50s; the line most labels agree with, within 3 pt; 5+ labels; same scale both ways within 3%), the area between the outer ticks (+0.3 step)
rendered, warped to north-up lon/lat NAD 83 (pyproj on a 24x24 grid), white paper see-through, saved as `{key}.webp` (~380 KB, git-ignored: copy to the server). Datum as readings_place;
a map that lands off its report's work area is dropped; held reports skipped. Served by `/api/surveys/maps` (+ `/{key}.webp`, `/{key}/check`; Admin) and drawn by ob-surveys.js
(row "Report maps placed on the ground", zoom 11+, kind ticks, see-through slider, card with the page + Sits right / Wrong).
Trial (60 random reports): 173 of 278 pages placed (38 PDFs not on this PC, the rest no clean tick fit or off the work area). By eye over satellite pictures: lakes, swamps,
streams and roads on 5 of 5 maps sit on the photo's. Limits: legends, insets and title blocks inside the tick frame come along; colour maps with a filled background hide the ground;
maps of local grids (no UTM numbers) and scanned maps are not placed.
Full run (2026-12-25/26): **8,357 maps placed** from 1,658 reports (12,571 pages tried; not placed: 2,120 too few tick labels, 992 no tick fit, 724 east/north scales differ,
177 under 5 labels agree, 171 off the work area, 18 scale out of range, 10 report too slow, 2 errors). 2.2 GB of webp. Kinds: magnetics 4,010, EM 2,806, sample maps 1,788, soil 1,331,
resistivity 1,291, VLF 1,098, IP 700. Run with `--workers 2` when the PC is short of memory; a report over 5 min is stopped (one PDF hangs on open) and marked 'report too slow'.

