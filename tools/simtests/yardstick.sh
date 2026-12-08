#!/usr/bin/env bash
# The balance yardstick: six real new games (three landings each on Viridia and Mars, record-built worlds with the starter
# rulebook), run side by side, then each planet's median milestone days. Usage: tools/simtests/yardstick.sh [days] [out-dir]
# Needs a Release build: dotnet build tools/simtests/SimTests.csproj -c Release -o <bin>; set BIN=<bin>.
set -u
DAYS=${1:-730}; OUT=${2:-yardstick-runs}; BIN=${BIN:?set BIN to the SimTests build folder}
mkdir -p "$OUT"
for i in 0 1 2 3 4 5; do
  d="$OUT/w$i"; rm -rf "$d"; cp -r "$BIN" "$d"
  (cd "$d" && KA_DAYS=$DAYS dotnet test SimTests.dll --filter "Name=NewGameYardstick\($i\)" --logger "console;verbosity=detailed" > ../run$i.txt 2>&1) &
done
wait
median() { sort -n | awk '{a[NR]=$1} END {if (NR==0) print "-"; else if (NR%2) print a[(NR+1)/2]; else print (a[NR/2]+a[NR/2+1])/2}'; }
LIMITS="$(dirname "$0")/../../Assets/_Project/Tests/EditMode/Game/BalanceBot.cs"   # the YARDSTICK-LIMIT lines (rules there)
limit() { grep -oE "YARDSTICK-LIMIT $1 $2 [0-9]+" "$LIMITS" | awk '{print $4}'; }
fail=0
for planet in Viridia Mars; do
  m1=(); m2=(); n=0
  for f in "$OUT"/run*.txt; do
    line=$(grep -m1 -oE "$planet new game \(new game, landing [0-9]+.*milestones [0-9] \(M1 day [0-9a-z]+, M2 day [0-9a-z]+\)" "$f") || continue
    n=$((n+1))
    land=$(echo "$line" | grep -oE 'landing [0-9]+' | head -1); a=$(echo "$line" | grep -oE 'M1 day [0-9a-z]+' | awk '{print $3}'); b=$(echo "$line" | grep -oE 'M2 day [0-9a-z]+' | awk '{print $3}')
    echo "$planet $land: M1 $a, M2 $b"
    [ "$a" = never ] && { echo "  FAIL: $planet $land never reached M1 (hard floor)"; fail=1; }
    m1+=("${a/never/99999}"); m2+=("${b/never/99999}")
  done
  [ "$n" -eq 3 ] || { echo "  FAIL: $planet has $n of 3 runs (see $OUT/run*.txt)"; fail=1; continue; }
  a=$(printf '%s\n' "${m1[@]}" | median); b=$(printf '%s\n' "${m2[@]}" | median); la=$(limit $planet M1); lb=$(limit $planet M2)
  echo "$planet median: M1 $a (limit $la), M2 $b (limit $lb) (99999 = never)"
  [ "${a%.*}" -le "$la" ] || { echo "  FAIL: $planet M1 median over its limit"; fail=1; }
  [ "${b%.*}" -le "$lb" ] || { echo "  FAIL: $planet M2 median over its limit"; fail=1; }
done
[ $fail -eq 0 ] && echo "YARDSTICK PASS" || echo "YARDSTICK FAIL"
exit $fail
