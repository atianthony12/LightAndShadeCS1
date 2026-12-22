#!/bin/bash
# FSR 3.1 against the mod's anti-aliasing and Dynamic Resolution, in numbers (FsrTest.cs), by two Unity 5.6 editors at once.
#   bash tools/fsr/run.sh <a work folder> [solvers for the first editor] [solvers for the second] [cases]
#   FSRT_COST=1 bash tools/fsr/run.sh <a work folder>      the cost in milliseconds instead (one editor, nothing else running)
#   FSRT_MOD=1 bash tools/fsr/run.sh <a work folder>       the mod's own effect with its shipped bundle: the cases beside the
#                                                          test's own FSR, and Dynamic Resolution's sizes (two editors at once)
#   FSRT_MOD=sliders bash tools/fsr/run.sh <a work folder> the mod's own effect with each of FSR's sliders at its ends
#   FSRT_MOD=cars bash tools/fsr/run.sh <a work folder>    the vehicles' motion given to FSR, pixel by pixel against Unity's rays, and its cost
#   FSRT_PORTABLE=1 ...                                    the Mac and Linux passes on Direct3D 11: the same numbers are wanted
#   FSRT_API=glcore ...                                    the same passes on OpenGL, as Linux runs them (a Mac's Metal cannot run here)
# Prints one line a case and solver; "edge" = the mean error at the shape's edge against 8 x 8 supersampling, "elsewhere" = the
# worst pixel off it (trails), "light" = brightness against the true one. Exit 1: an editor failed, or a case is missing.
H="$(cd "$(dirname "$0")" && pwd)"; U="${UNITY:-/c/Program Files/Unity/Editor/Unity.exe}"; mkdir -p "$1"; D="$(cd "$1" && pwd)"
A="${2:-aliased,temporal,smaa+t,fsr,smaa+fsr,temporal+own,smaa+t+own}"; B="${3:-fsr+own,smaa+fsr+own,fsr-1.5x,fsr-1.5x+own,dr75+smaa+t,dr200}"
C="${4:-still,pan-slow,pan-fast,wires-still,wires-pan,car-slow,car-fast,noise-soft,nonfinite}"
if [ "$FSRT_MOD" = 1 ]; then A="smaa+fsr,mod-fsr,mod-fsr-vectors,smaa+t,mod-smaa+t"; B=""; C="still,pan-slow,pan-up,pan-fast,wires-still,noise-soft,bright,nonfinite"; fi
if [ "$FSRT_MOD" = sliders ]; then A="mod-fsr,mod-s0,mod-s100,mod-m0,mod-m100"; B="mod-t50,mod-t100,mod-crisp,mod-calm,smaa+t"; fi
one() {
    bash "$H/make-project.sh" "$D/$1" && cd "$D/$1/UnityProject" && : > fsr-test-output.txt
    FSRT_MOD="$3" FSRT_SOLVERS="$2" FSRT_CASES="$C" "$U" -batchmode -force-${FSRT_API:-d3d11} -projectPath "$(cygpath -w "$PWD")" -executeMethod FsrTest.Run -logFile "$(cygpath -w "$D/$1.log")" > /dev/null 2>&1
}
if [ "$FSRT_MOD" = cars ]; then one a "" cars; grep "^motion\|^EXC" "$D/a/UnityProject/fsr-test-output.txt"; grep -q "^motion PASS" "$D/a/UnityProject/fsr-test-output.txt"; exit; fi
if [ "$FSRT_COST" = 1 ]; then one a "$A"; cat "$D/a/UnityProject/fsr-test-output.txt"; exit; fi
one a "$A" 0 & one b "$B" "$FSRT_MOD" & wait
for p in a b; do grep -q '^done' "$D/$p/UnityProject/fsr-test-output.txt" || { echo "FAIL  editor $p did not finish: $D/$p.log"; bad=1; }; done
if grep -hE '^Shader error|error CS|Releasing render texture that is set to be RenderTexture.active' "$D"/[ab].log; then bad=1; fi
if [ "$FSRT_MOD" = 1 ]; then
    grep '^allocation fallback' "$D/b/UnityProject/fsr-test-output.txt"
    if grep -h "^check .*FAIL" "$D"/[ab]/UnityProject/fsr-test-output.txt; then bad=1; fi
    [ "$(grep -c '^allocation fallback' "$D/b/UnityProject/fsr-test-output.txt")" = 5 ] || bad=1
fi
cat "$D"/[ab]/UnityProject/fsr-test-output.txt | grep "^case\|^EXC\|^injected\|^size\|^mod \|^switched\|^two\|^chosen\|^check\|^log" | sort -s -k2,2
want=$(( $(echo "$A${B:+,$B}" | tr ',' '\n' | wc -l) * $(echo "$C" | tr ',' '\n' | wc -l) )); got=$(cat "$D"/[ab]/UnityProject/fsr-test-output.txt | grep -c '^case')
[ "$want" = "$got" ] || { echo "FAIL  $got of $want lines"; bad=1; }
exit ${bad:-0}
