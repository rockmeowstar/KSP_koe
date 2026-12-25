#!/bin/sh
# Local stand only. Read the process counters, never signal the player.
set -eu
out=${KOE_OFFLINE_STAND_LOG:?}/player-resources.tsv
printf 'uptime_s\tRSS_KiB\tHighWater_KiB\tAnonymous_KiB\tSwap_KiB\tCPU_ticks\n' >"$out"
for n in $(seq 1 180); do
    for name in /proc/[0-9]*/comm; do
        if read -r line <"$name" && [ "$line" = "KSP.x86_64" ]; then
            dir=${name%/*}
            break 2
        fi
    done
    sleep 0.25
done
[ -n "${dir:-}" ] || exit 1
while [ -r "$dir/status" ]; do
    awk '
        FILENAME == "/proc/uptime" {tm=$1;next}
        FILENAME ~ "/stat$" {cpu=$14+$15;next}
        /^VmRSS:/ {rss=$2}
        /^VmHWM:/ {hwm=$2}
        /^RssAnon:/ {anon=$2}
        /^VmSwap:/ {swap=$2}
        END {if (rss && hwm) printf "%s\t%d\t%d\t%d\t%d\t%d\n",tm,rss,hwm,anon,swap,cpu}
    ' /proc/uptime "$dir/stat" "$dir/status" >>"$out" || break
    sleep 0.5
done
