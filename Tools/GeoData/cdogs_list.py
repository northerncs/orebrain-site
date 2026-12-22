"""List every Ontario survey in the federal Canadian Database of Geochemical Surveys (CDoGS):
who ran it, sample type, year, and its download links. Writes a CSV. Usage: python cdogs_list.py svylist.htm out.csv"""
import csv, html, re, sys, time, urllib.request

BASE = "https://geochem.nrcan.gc.ca/cdogs/content/svy/"

def get(url):
    for i in range(3):
        try:
            return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "geodata-list/1.0"}), timeout=60).read().decode("utf-8", "replace")
        except Exception:
            time.sleep(3)
    return ""

def text(s): return re.sub(r"\s+", " ", html.unescape(re.sub(r"<[^>]+>", " ", s))).strip()

t = open(sys.argv[1], encoding="utf-8", errors="replace").read()
surveys = {}
for r in re.findall(r"<tr.*?</tr>", t, re.S):
    cells = [text(c) for c in re.findall(r"<td.*?</td>", r, re.S)]
    m = re.search(r'href="\.\./svy/(svy\d+)_e\.htm"', r)
    if not m or len(cells) < 5: continue
    key = m.group(1)
    s = surveys.setdefault(key, {"key": key, "prov": set(), "types": set(), "year": cells[3], "title": cells[4]})
    s["prov"].add(cells[2]); s["types"].add(cells[1])
on = [s for s in surveys.values() if "ON" in s["prov"]]
print(len(on), "Ontario surveys")
out = csv.writer(open(sys.argv[2], "w", newline="", encoding="utf-8"))
out.writerow(["key", "types", "year", "provs", "agency", "sites", "title", "files", "bytes", "page"])
for s in on:
    p = get(BASE + s["key"] + "_e.htm"); time.sleep(0.5)
    body = text(p)
    ag = re.search(r"Location map .*? detailed map: (.*?) (Analytical Data|Extended Metadata|Survey Description)", body)
    sites = re.search(r"(\d[\d,]*)\s+(?:\w+\s+){0,3}samples? (?:were|was)", body)
    files = re.findall(r'href="([^"]*(?:download|FileID|\.zip|\.xlsx?|\.csv)[^"]*)"', p, re.I)
    sizes = [int(x) for x in re.findall(r"\)\s*</td>\s*<td[^>]*>\s*(\d{3,})\s*</td>", p)]
    out.writerow([s["key"], ";".join(sorted(s["types"])), s["year"], ";".join(sorted(s["prov"])), ag.group(1) if ag else "",
                  sites.group(1) if sites else "", s["title"], " ".join(sorted(set(files))), sum(sizes), BASE + s["key"] + "_e.htm"])
