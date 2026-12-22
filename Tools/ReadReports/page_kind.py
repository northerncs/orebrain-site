"""Which pages need the page image, not just the scanned text; and which reports are not mineral exploration. Used by rebuild_cards.py."""
import collections, re
WORD = re.compile(r"[A-Za-z]{3,}")
def vocab(con, least=25):
    c = collections.Counter()
    for (b,) in con.execute('select body from pages'): c.update({w.lower() for w in WORD.findall(b)})
    return {w for w, n in c.items() if n >= least}
ASSAY = re.compile(r'\b(assay\w*|certificate|oz\.?\s*(?:/|per)\s*t\w*|g/t|gpt|ppm|ppb|% ?(?:cu|ni|zn|pb|mo)|(?:cu|ni|zn|pb|au|ag|mo) ?%|sample (?:no|number|#)|trace|tr\.|nil)\b', re.I)
LOG = re.compile(r'\b(drill(?:ing)? (?:hole )?(?:log|record|report)|diamond drill|hole (?:no|number|#)|collar|bearing|azimuth|dip|casing|core|footage|from\s+to|end of hole|overburden)\b', re.I)
def kind(s, voc):
    w = [x.lower() for x in WORD.findall(s)]; ok = sum(x in voc for x in w) / max(len(w), 1); num = len(re.findall(r'\d+', s))
    if ok < .80 or len(w) < 30: return 'garbled', ok
    if len(ASSAY.findall(s)) >= 3 and num >= 25: return 'assay', ok
    if len({x.lower() for x in LOG.findall(s)}) >= 3 and num >= 15: return 'log', ok
    return '', ok
OIL = re.compile(r'\b(oil and gas|petroleum|natural gas|gas well|oil well|cable tool|rotary rig|trenton|salina|sylvania|oriskany|bass islands?|cobourg|shadow lake|gull river|manitoulin dolomite|initial gas|imperial oil|consumers.? gas|polar ?gas|pipe ?line|geotechnical|moisture content)\b', re.I)
MIN = re.compile(r'\b(gold|silver|copper|nickel|zinc|uranium|iron ore|magnetite|pyrite|pyrrhotite|chalcopyrite|mineral\w*|kimberlite|lithium|platinum|graphite|talc|gypsum|salt mine|quarry|dolostone|assays?|geophysic\w*|electromagnetic|magnetometer|prospect\w*|greenstone|basalt|granite|diorite|gneiss|lignite|kaolin)\b', re.I)
def off_topic(text):
    """Oil and gas wells, pipeline soil studies. Needs 3+ such words and next to no mineral words; the reader flags what this misses."""
    a, b = len(OIL.findall(text)), len(MIN.findall(text)); return (a >= 3 and a > 3 * b), a, b
