# Reading reports on the Max plan (a Claude Code job, not a server worker)

Ask Claude Code in this repo: "read the next batch of reports with Tools/ReadReports, run `<name>`, model haiku". Steps:
1. PDFs go in `App_Data/<folder>` (never in git). `fetch_sample.py` is how the 20 test files were picked and downloaded; go gently on the province's site.
2. `python make_batches.py <pdfs> App_Data/reads/<run>/<model>` lists what is unread, ~55 pages a batch. Stopping and restarting is safe.
3. One helper agent per batch (5 at a time worked), told to follow `PROMPT.md`, with the folder, files and page counts, output folder and model label.
4. `python load_reads.py App_Data/reads/<run>/<model> --run <run> --model <model>` loads SourceDocs / SourcePages / Facts (IsTest unless `--live`).
5. `python compare.py <folder A> <folder B> -v` shows where two readers disagree; settle those on the page itself.
Check the plan's weekly % before and after, and stop well short of the limit: it is shared with all of Graham's other Claude work.

**Known limit (2026-12-18):** Haiku puts values on the wrong row when typed assay columns drift, and the prompt does not cure it. Re-read drill logs that
have gold values, and poor scans, with Sonnet before using them.
