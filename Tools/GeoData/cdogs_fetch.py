"""Download the standardised spreadsheets of the Ontario surveys run by the Geological Survey of Canada (federal,
Open Government Licence - Canada) from CDoGS. Input: CSV from cdogs_list.py. Output folder gets one subfolder per survey
and fetch-log.csv. Provincial (OGS) surveys are skipped: their licence is not settled.
Usage: python cdogs_fetch.py cdogs-ontario.csv D:\\OreBrain-reports\\geochem\\cdogs"""
import csv, os, re, sys, time, urllib.request

def get(url, binary=False):
    for i in range(3):
        try:
            b = urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "geodata-fetch/1.0"}), timeout=300).read()
            return b if binary else b.decode("utf-8", "replace")
        except Exception as e:
            err = e; time.sleep(5)
    raise err

src, out = sys.argv[1], sys.argv[2]
os.makedirs(out, exist_ok=True)
log = csv.writer(open(os.path.join(out, "fetch-log.csv"), "a", newline="", encoding="utf-8"))
for r in csv.DictReader(open(src, encoding="utf-8")):
    if "Geological Survey of Canada" not in r["agency"]:
        continue
    k = r["key"]
    try:
        page = get(f"https://geochem.nrcan.gc.ca/cdogs/content/svy_dat/{k}_e.dat.htm")
    except Exception as e:
        log.writerow([k, "", "no data page", str(e)]); continue
    links = sorted(set(re.findall(r'href="(https://geochem\.nrcan\.gc\.ca/ftp/data/raw_data/svy/[^"]+\.xlsx)"', page)))
    if not links:
        log.writerow([k, "", "no spreadsheets", ""]); print(k, "none"); continue
    d = os.path.join(out, k); os.makedirs(d, exist_ok=True)
    for u in links:
        f = os.path.join(d, u.rsplit("/", 1)[1])
        if os.path.exists(f) and os.path.getsize(f) > 0:
            continue
        try:
            b = get(u, True); open(f, "wb").write(b); log.writerow([k, u, "ok", len(b)])
        except Exception as e:
            log.writerow([k, u, "failed", str(e)])
        time.sleep(0.5)
    print(k, len(links), "files")
