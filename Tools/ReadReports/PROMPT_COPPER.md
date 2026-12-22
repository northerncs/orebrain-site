# Copper-nickel re-read (added to PROMPT.md; first used for run `thierry1`, 2026-12-22)

Follow `PROMPT.md` in full. These rules **replace** its "Assays" rule, because the first reading of these reports put gold first and kept only
the top 20 of every other metal, so copper was nearly all lost.

## Assays, copper first
- Order of interest: **copper (Cu), nickel (Ni)**, then cobalt (Co), platinum (Pt), palladium (Pd), gold (Au), silver (Ag). Other elements: leave out.
- One entry per sample and element, as in PROMPT.md, with the hole name and the from / to depth whenever the page (or the log it ties to) gives them.
- If a file has more than 250 results of these seven elements: keep **every Cu and Ni result at or above 0.1 % (1,000 ppm)**, every Pt, Pd or Au at or
  above 0.3 g/t (300 ppb), and the highest 20 of each remaining element; set `assays_truncated` true and `assays_seen` = your count of all results.
- **Reported intervals** ("12.5 ft of 2.1 % Cu", a table of significant intersections, weighted averages, composites): add them as assays too, with
  from / to and the hole, and start `note` with `interval:` plus how the page describes it ("weighted average", "composite", "intersection").
- **Resource or reserve figures** (tonnes at a grade) and **production figures**: not assays. Put them in `summary` with their page, and say whose
  estimate and what year, exactly as printed.
- Copper and nickel are often in **%** on old logs and in **ppm** on modern certificates: copy the unit as printed. Old logs may say "Cu %" in the
  column heading only: use it and say so in `note`.
- **Estimated by eye** ("2 % chalcopyrite", "heavy sulphides") is not an assay: put it under `rocks` with the hole and interval, never in `assays`.
- On a lab certificate, take the sample's own result, not reference material (CRM), blank or duplicate rows. Standards often have names like
  CDN-, OREAS, ME-, GBM- or "STD": leave them out.
- A sample number that also appears on a log page: record the result once (from the certificate) and give the log's hole and depth in `note`.
