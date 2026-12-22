"""Free first picture: tags every downloaded report with the metals its own PDF text talks about most (word counts, no AI), plus where and when it is.
   python tag_metals.py <text.db> <out.json>
Where the province lists the report's commodities (AssessmentFiles.Commodities, about 3 in 10) those are the tags ("listed"). Otherwise a metal is "main" from the words
when it has at least 5 mentions and at least a quarter of the top metal's count ("words"). Assay columns ("Au ppb", "g/t Au") count 3 each. Industrial comes only from the province's list (talc, gypsum etc. are mostly rock descriptions). Word counts are a rough guide:
place and company names (Copper Cliff, Arctic Star Diamonds) count too, and a scan with no text gets no tags. Location = centre of the report's box in AssessmentFiles."""
import collections, json, re, sqlite3, sys, pyodbc
db, out = sys.argv[1], sys.argv[2]
M = {  # metal: words that count for it (whole words, any case)
    'Gold': r'gold|auriferous', 'Copper': r'copper|chalcopyrite|bornite', 'Nickel': r'nickel|pentlandite', 'Zinc': r'zinc|sphalerite',
    'Lead': r'galena', 'Silver': r'silver|argentite', 'PGE': r'platinum|palladium|pge|pgm', 'Uranium': r'uranium|uraninite|pitchblende',
    'Lithium': r'lithium|spodumene|lepidolite', 'Cobalt': r'cobalt|cobaltite', 'Molybdenum': r'molybdenum|molybdenite', 'Iron': r'iron ore|taconite|hematite ore|magnetite ore',
    'Diamonds': r'kimberlites?|diamondiferous|micro-?diamonds?|diamond indicator\w*', 'Graphite': r'flake graphite|graphite (?:deposit|mineralization|content|grades?|showings?|occurrences?|property|project)', 'Rare earths': r'rare earths?|ree', 'Chromium': r'chromite|chromium',
    'Tungsten': r'tungsten|scheelite|wolframite', 'Titanium-vanadium': r'ilmenite|vanadium|titanium', 'Industrial': r'talc|nepheline syenite|silica sand|gypsum|wollastonite|industrial minerals?|aggregate (?:pits?|deposits?|resources?|sources?|licen[cs]e)|dimension stone|building stone'}
U = r'(?:ppb|ppm|g/t|g/tonne|oz/t|oz/ton|opt|%)'
A = {'Gold': 'Au', 'Copper': 'Cu', 'Nickel': 'Ni', 'Zinc': 'Zn', 'Silver': 'Ag', 'PGE': 'P[td]', 'Lithium': 'Li2?O?', 'Uranium': 'U3O8', 'Cobalt': 'Co', 'Molybdenum': 'Mo(?:S2)?'}
# names, not metal: "Lake Shore Gold Corp.", "Gold Fields", "Delta Uranium Inc.", "Copper Cliff", "Cobalt Group" (rocks) - dropped before counting (case as printed)
NAME = re.compile(r'\b(?:Gold|GOLD|Copper|COPPER|Nickel|NICKEL|Cobalt|COBALT|Uranium|URANIUM|Silver|SILVER|Zinc|ZINC|Lithium|LITHIUM|Diamonds?|DIAMONDS?|Platinum|PLATINUM|Graphite|GRAPHITE)'
                  r'\s+(?:Corp\w*|CORP\w*|Fields|FIELDS|Mines?|MINES?|Mining|MINING|Resources?|RESOURCES?|Inc|INC|Ltd|LTD|Limited|LIMITED|Co|CO|Company|COMPANY|Explorations?|EXPLORATIONS?|Ventures|VENTURES|'
                  r'Lake|LAKE|River|RIVER|Cliff|CLIFF|Rim|RIM|Township|TOWNSHIP|Twp|Block|BLOCK|Camp|CAMP|Group|GROUP|Embayment|Formation|Creek|CREEK|Hill|HILL|Star|STAR|Reef|Eagle|EAGLE|Bar|Point|Bay|BAY|Island|Canyon|Bullet|Standard|Hawk|Crest|Rush|Cup|Cross|Strike|Bug|Shore|Trail|Range|Moun\w*|Belt|Pond|Run)\b')
NAME2 = re.compile(r'\b(?:[A-Z][A-Za-z]+\s+){1,3}(?:Gold|GOLD|Uranium|URANIUM|Nickel|NICKEL|Copper|COPPER|Diamonds?|DIAMONDS?|Lithium|LITHIUM|Cobalt|COBALT)\s+(?:Corp\w*|CORP\w*|Inc|INC|Ltd|LTD|Limited|LIMITED|Mines|MINES|Resources|RESOURCES)\b')
NAME3 = re.compile(r'\bcobalt(?:[\s-]+(?:silver[\s-]+)?(?:conglomerates?|sediments?|sedimentary|series|group|formation|embayment|plain|basin|area|camp|district|town|limits?|lake|slates?|greywackes?|gowganda|huronian|rocks?|cover|map|sheet)\b)'
                   r'|\b(?:town of|from|near|at|to|north of|south of|east of|west of)\s+cobalt\b(?![\s-]*(?:values?|content|assays?|minerali\w*|bloom|sulph\w*|arsen\w*|veins?|ppm|%|and|,))', re.I)   # the rock unit and the town, not the metal
AR = {k: re.compile(rf'\b{U}\s*{v}\b|\b{v}\s*\(?{U}') for k, v in A.items()}
R = {k: re.compile(r'\b(?:' + v + r')\b', re.I) for k, v in M.items()}
con = sqlite3.connect(f'file:{db}?mode=ro', uri=True); cnt = collections.defaultdict(collections.Counter); words = collections.Counter()
for t, body in con.execute('select f.tech_id, body from pages join pageinfo i on i.id=pages.rowid join files f on f.file=i.file'):
    words[t] += body.count(' '); body = NAME3.sub(' ', NAME.sub(' ', NAME2.sub(' ', body)))
    for k, r in R.items():
        n = len(r.findall(body))
        if n: cnt[t][k] += n
    for k, r in AR.items():
        n = len(r.findall(body))
        if n: cnt[t][k] += 3 * n
drv = [d for d in pyodbc.drivers() if 'ODBC Driver' in d][-1]
q = pyodbc.connect(f'Driver={{{drv}}};Server=.;Database=orebrain_dev;Trusted_Connection=yes;TrustServerCertificate=yes').cursor()
meta = {r[0]: r for r in q.execute('select TechId,Township,District,YearTo,PerformedFor,WorkGroup,Commodities,InfoLink,(MinLon+MaxLon)/2,(MinLat+MaxLat)/2,Property from AssessmentFiles')}
L = {'gold': 'Gold', 'copper': 'Copper', 'nickel': 'Nickel', 'zinc': 'Zinc', 'lead': 'Lead', 'silver': 'Silver', 'platinum': 'PGE', 'palladium': 'PGE', 'platinum group elements': 'PGE',
     'uranium': 'Uranium', 'thorium': 'Uranium', 'lithium': 'Lithium', 'cobalt': 'Cobalt', 'molybdenum': 'Molybdenum', 'iron': 'Iron', 'diamond': 'Diamonds', 'graphite': 'Graphite',
     'rare earth elements': 'Rare earths', 'chromium': 'Chromium', 'tungsten': 'Tungsten', 'titanium': 'Titanium-vanadium', 'vanadium': 'Titanium-vanadium', 'magnetite': 'Iron', 'dolomite (metals)': 'Other metals'}
L.update({x: 'PGE' for x in ('iridium', 'osmium', 'rhodium', 'ruthenium')})
L.update({x: 'Rare earths' for x in 'cerium dysprosium erbium europium gadolinium holmium lanthanum lutetium neodymium praseodymium samarium scandium terbium thulium ytterbium yttrium'.split()})
L.update({x: 'Other metals' for x in 'aluminum antimony arsenic beryllium bismuth cadmium cesium gallium indium manganese mercury niobium rubidium selenium strontium tantalum tellurium tin zircon'.split()})
def listed(s, c=None):
    out = []
    for x in (s or '').split(','):
        k = L.get(x.strip().lower(), 'Industrial' if x.strip() else None)
        if k and k not in out: out.append(k)
    return sorted(out, key=lambda k: -(c or {}).get(k, 0))   # most talked-about listed metal first
rows = []
for (t,) in con.execute('select distinct tech_id from files'):
    m = meta.get(t)
    if not m or m[8] is None: continue
    c = cnt[t]; top = max(c.values(), default=0); words_main = [k for k, n in c.most_common() if n >= 5 and n * 4 >= top and k != 'Industrial']   # talc etc. are mostly rock words: Industrial only from the list
    main = listed(m[6], c) or words_main
    rows.append(dict(id=t, lon=round(m[8], 4), lat=round(m[9], 4), twp=m[1], dist=m[2], year=m[3], co=m[4], work=(m[5] or '').split(',')[0].strip(), listed=m[6],
                     link=m[7], prop=m[10], main=main, how='listed' if listed(m[6]) else 'words' if main else '', words_main=words_main, counts=dict(c.most_common(6)), words=words[t]))
json.dump(rows, open(out, 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
print(len(rows), 'reports placed;', sum(not r['main'] for r in rows), 'with no main metal;', sum(not r['words'] for r in rows), 'with no text')
lr = [r for r in rows if r['how'] == 'listed' and r['words_main']]; print('test on listed reports: word tags include a listed metal', sum(bool(set(r['words_main']) & set(r['main'])) for r in lr), 'of', len(lr),
      '; first word tag listed', sum(r['words_main'][0] in r['main'] for r in lr)); print('tags from', collections.Counter(r['how'] or 'none' for r in rows))
print('main metal (first named):', collections.Counter(r['main'][0] for r in rows if r['main']).most_common())
print('any main:', collections.Counter(k for r in rows for k in r['main']).most_common())
