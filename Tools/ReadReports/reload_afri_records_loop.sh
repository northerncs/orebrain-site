#!/bin/sh
# Reloads AssessmentRecords every 30 min while fetch_afri_records.py runs, and once more when its log says "finished" (2026-12-22).
D=D:/OreBrain-reports/afri-records
cd "$(dirname "$0")"
while :; do
  python load_afri_records.py $D/records.jsonl >> $D/load.log 2>&1
  grep -q "^finished\|^STOPPED" $D/fetch.log && break
  sleep 1800
done
