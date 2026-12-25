"""Loads find_surveys.py's JSONL into OntarioSurveys (orebrain_dev on .). Replaces the rows of the same run name; safe to re-run.
   python load_surveys.py <surveys.jsonl> [--run surveys1]
Held reports (App_Data/held-reports.txt, Kirkland Gold owner-only) are never loaded; no file = no load.
Reports the province doesn't list in AssessmentFiles (no work area) are skipped: nothing to place them by."""
import argparse, json, sys, pyodbc
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
ap = argparse.ArgumentParser(); ap.add_argument('src'); ap.add_argument('--run', default='surveys1'); a = ap.parse_args()
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
cn = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes'); cur = cn.cursor()
year = {t: y for t, y in cur.execute('select TechId, YearTo from AssessmentFiles')}
import os
HELD = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'App_Data', 'held-reports.txt')
if not os.path.exists(HELD): sys.exit('no App_Data/held-reports.txt: refusing to load (held reports must never show)')
held = {l.strip() for l in open(HELD, encoding='utf-8') if l.strip() and not l.startswith('#')}
rows = []; skipped = 0; nheld = 0
cut = lambda s, n: (s[:n - 1] + '…') if s and len(s) > n else s
for line in open(a.src, encoding='utf-8'):
    r = json.loads(line)
    if r['id'] not in year: skipped += 1; continue
    if r['id'] in held: nheld += 1; continue
    rows.append((r['id'], r['kind'], r['airborne'], r['source'], year[r['id']], cut(', '.join(r.get('instruments', [])), 200) or None,
                 cut(', '.join(r.get('contractors', [])), 200) or None, r.get('line_spacing_m'), r.get('station_spacing_m'), r.get('line_km'),
                 'grid_tie' in r, r.get('reading_pages_n', 0), r.get('readings_with_utm', 0), r.get('map_pages_n', 0), 'digital_data' in r,
                 json.dumps(r, ensure_ascii=False, separators=(',', ':')), a.run))
cur.execute('DELETE FROM OntarioSurveys WHERE Run = ?', a.run)
cur.fast_executemany = True
for i in range(0, len(rows), 5000):
    cur.executemany('INSERT INTO OntarioSurveys (TechId, Kind, Airborne, Source, Year, Instruments, Contractors, LineSpacingM, StationSpacingM, LineKm, HasGridTie, '
                    'ReadingPages, ReadingPagesUtm, MapPages, HasDigitalData, Detail, Run) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)', rows[i:i + 5000])
cn.commit()
print(f'{len(rows)} surveys loaded as run {a.run}; {skipped} skipped (report not in AssessmentFiles), {nheld} held reports left out')
