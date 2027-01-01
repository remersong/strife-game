#!/bin/zsh
# Runs the installed app on a connected iPhone, prints timings and fetches
# screenshots into Build/. Usage: bench.sh <device id> [workshop|board|miniature] [battle]
cd ${0:h}; mkdir -p Build
log=Build/bench.log; : > $log
xcrun devicectl device process launch --terminate-existing --console --device $1 --environment-variables "{\"STRIFE_BENCH\":\"${3:-1}\",\"STRIFE_LOOK\":\"${2:-workshop}\"}" com.playstrife.app >> $log 2>&1 &
run=$!
for i in {1..75}; do grep -q 'BENCH done' $log && break; kill -0 $run 2>/dev/null || break; sleep 1; done
kill $run 2>/dev/null
grep -o 'BENCH .*' $log || tail -5 $log
for shot in near far night; do
  xcrun devicectl device copy from --device $1 --domain-type appDataContainer --domain-identifier com.playstrife.app --source Documents/bench-$shot.png --destination Build/bench-$shot.png >/dev/null 2>&1 || echo "no $shot picture"
done
