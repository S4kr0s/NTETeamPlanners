#!/bin/sh
# Builds the app and draws pages on the Windows PC, without showing anything there.
# render.sh <data folder> <output folder> page …      (pages and options: see app/Snapshot.cs)
set -e
cd "$(dirname "$0")/.."
data=$1; out=$2; shift 2
pc=$(cat private/pc) # ssh command for a Windows PC
dir=C:/Tools/NTEPlanner
dotnet publish app -c Release -o build/app 2>&1 | grep -E "error|warn" && exit 1
$pc "if not exist C:\\Tools\\NTEPlanner\\data mkdir C:\\Tools\\NTEPlanner\\data" # keeps a copy of the account there: delete the folder when done, and build/app/.sent with it
if [ -f build/app/.sent ]; then newer="-newer build/app/.sent"; else newer=""; fi
(cd build/app && find . -type f $( [ -n "$newer" ] && echo "-newer .sent" ) ! -name .sent -print0 | COPYFILE_DISABLE=1 tar --null -T - -cf - 2>/dev/null) | $pc "tar -xf - -C $dir"
touch build/app/.sent
COPYFILE_DISABLE=1 tar -C "$data" -cf - --exclude icons . | $pc "(if not exist C:\\Tools\\NTEPlanner\\data mkdir C:\\Tools\\NTEPlanner\\data) & tar -xf - -C $dir/data"
$pc "cd /d C:\\Tools\\NTEPlanner & rmdir /s /q out 2>nul & start /wait \"\" \"NTE Planner.exe\" --render data out $*"
mkdir -p "$out"
$pc "tar -cf - -C $dir/out ." | tar -xf - -C "$out"
[ -f "$out/error.txt" ] && { cat "$out/error.txt"; rm "$out/error.txt"; exit 1; } || true
