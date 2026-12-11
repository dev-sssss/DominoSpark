#!/bin/zsh -l
# Domino Spark: runs Claude Code headlessly with YOUR Anthropic API key, in two phases:
#   Phase 1  _design_spec/automation/PHASE1_PROMPT.md  -> UI overhaul, 10 new joins, 7x12-11x16 grids, themes, levels
#   Phase 2  _design_spec/automation/PHASE2_PROMPT.md  -> over-the-air level packs + themes from https://sssss.co.in/domino-spark/levels/
# Double-click it in Finder, or run:  ./RUN_CLAUDE_OVERHAUL.command        (both phases)
#                                     ./RUN_CLAUDE_OVERHAUL.command 2      (phase 2 only)
# The work resumes where it stopped: each session reads and updates _design_spec/PROGRESS.md, and a phase counts as
# done only when its PHASEn_DONE marker is written there. Spend is capped (see the limits below). Logs: _design_spec/automation/logs/
set -u

# ---- limits (USD, from Claude Code's own cost estimate; edit if you like) -------------------------------------
TOTAL_BUDGET=${TOTAL_BUDGET:-50}           # hard ceiling across every run of this script
PHASE1_TOTAL=${PHASE1_TOTAL:-38}           # phase 1 may use at most this much in total ...
PHASE2_TOTAL=${PHASE2_TOTAL:-12}           # ... so phase 2 always keeps its share
PHASE1_BUDGET_PER_RUN=${PHASE1_BUDGET_PER_RUN:-20}
PHASE2_BUDGET_PER_RUN=${PHASE2_BUDGET_PER_RUN:-12}
MAX_RUNS_PER_PHASE=${MAX_RUNS_PER_PHASE:-4}
MODEL=${CLAUDE_MODEL:-opus}
# -----------------------------------------------------------------------------------------------------------------

REPO="${0:A:h}"
SPEC="$REPO/_design_spec"; AUTO="$SPEC/automation"; LOGS="$AUTO/logs"; SPENT_FILE="$AUTO/.spent_usd"
mkdir -p "$LOGS"
cd "$REPO" || exit 1
say() { print -P "%F{cyan}[domino-claude]%f $*"; }
fail() { print -P "%F{red}[domino-claude] $*%f"; print "Press Return to close."; read -r _; exit 1; }

# ---- API key: environment -> macOS Keychain -> ask once and save to Keychain -----------------------------------
KC_SERVICE="anthropic-api-key-claude-cli"
if [[ -z "${ANTHROPIC_API_KEY:-}" ]]; then
  ANTHROPIC_API_KEY=$(security find-generic-password -a "$USER" -s "$KC_SERVICE" -w 2>/dev/null)
fi
if [[ -z "${ANTHROPIC_API_KEY:-}" ]]; then
  print -n "Paste your Anthropic API key (hidden; saved in your macOS Keychain for next time): "
  read -rs ANTHROPIC_API_KEY; print
  [[ $ANTHROPIC_API_KEY == sk-ant-* ]] || fail "That doesn't look like an Anthropic API key (it should start with sk-ant-)."
  security add-generic-password -U -a "$USER" -s "$KC_SERVICE" -w "$ANTHROPIC_API_KEY" || fail "Could not save the key to Keychain."
fi
export ANTHROPIC_API_KEY

# ---- preflight --------------------------------------------------------------------------------------------------
if ! command -v claude >/dev/null 2>&1; then
  say "Claude Code CLI not found - installing it with npm..."
  npm install -g @anthropic-ai/claude-code || fail "npm install of Claude Code failed."
fi
say "Claude Code $(claude --version 2>/dev/null)"
command -v python3 >/dev/null || fail "python3 is missing."
[[ -f "$SPEC/CLAUDE_BUILD_PROMPT.md" ]] || fail "_design_spec/CLAUDE_BUILD_PROMPT.md is missing."
free_gb=$(df -g "$REPO" | awk 'NR==2{print $4}')
(( free_gb < 5 )) && say "%F{yellow}Warning: only ${free_gb} GB free on disk; Unity builds need ~3-5 GB.%f"
pgrep -fil "Unity.*projectpath.*DominoSpark" >/dev/null && say "%F{yellow}Warning: DominoSpark is open in the Unity editor - close it so headless builds can run.%f"

# Branch + commit the spec pack (never resets or discards anything).
cur=$(git branch --show-current)
if [[ $cur != feat/expansion-ui-overhaul ]]; then
  if git show-ref --verify --quiet refs/heads/feat/expansion-ui-overhaul; then git switch feat/expansion-ui-overhaul || fail "git switch failed"
  else git switch -c feat/expansion-ui-overhaul || fail "git switch -c failed"; fi
fi
grep -q '_design_spec/automation/logs/' .gitignore 2>/dev/null || printf '\n# Claude automation run logs\n_design_spec/automation/logs/\n_design_spec/automation/.spent_usd*\n.DS_Store\n' >> .gitignore
git add .gitignore _design_spec RUN_CLAUDE_OVERHAUL.command 2>/dev/null
if ! git diff --cached --quiet; then git commit -q -m "docs: add expansion & UI overhaul design spec and Claude automation" && say "Spec committed on $(git branch --show-current)."; fi

caffeinate -dimsu -w $$ &   # keep the Mac awake while this window runs

spent() { cat "${1:-$SPENT_FILE}" 2>/dev/null || echo 0; }
add_spent() { # amount file
  python3 -c "import sys;print(round(float(sys.argv[1])+float(sys.argv[2]),4))" "$(spent "$2")" "$1" > "$2.tmp" && mv "$2.tmp" "$2"; }
run_cost() { python3 - "$1" <<'PY'
import json, sys
c = 0.0
for line in open(sys.argv[1], errors="ignore"):
    try:
        e = json.loads(line)
    except ValueError:
        continue
    if e.get("type") == "result":
        c = float(e.get("total_cost_usd") or 0)
print(c)
PY
}

run_phase() { # phase-number prompt-file per-run-budget marker phase-total
  local n=$1 prompt=$2 per_run=$3 marker=$4 phase_total=$5 i
  local phase_file="$SPENT_FILE.phase$n"
  for (( i = 1; i <= MAX_RUNS_PER_PHASE; i++ )); do
    if grep -q "^$marker" "$SPEC/PROGRESS.md" 2>/dev/null; then say "Phase $n is done ($marker found)."; return 0; fi
    local left=$(python3 -c "print(max(0.0, round(min($TOTAL_BUDGET - $(spent), $phase_total - $(spent "$phase_file")), 2)))")
    if python3 -c "import sys; sys.exit(0 if $left < 2 else 1)"; then say "Budget for phase $n used up (phase cap \$$phase_total, total cap \$$TOTAL_BUDGET) - stopping."; return 1; fi
    local cap=$(python3 -c "print(min($per_run, $left))")
    local log="$LOGS/phase${n}_run${i}_$(date +%Y%m%d_%H%M%S).jsonl"
    say "Phase $n, run $i/$MAX_RUNS_PER_PHASE - cap \$$cap (spent so far \$$(spent) of \$$TOTAL_BUDGET). Log: $log"
    claude -p "$(cat "$prompt")" \
      --model "$MODEL" \
      --append-system-prompt-file "$AUTO/SYSTEM_RULES.md" \
      --dangerously-skip-permissions \
      --max-budget-usd "$cap" \
      --output-format stream-json --verbose \
      --name "domino-phase$n-run$i" \
      2>&1 | tee "$log" | python3 "$AUTO/show_progress.py"
    local c=$(run_cost "$log"); add_spent "$c" "$SPENT_FILE"; add_spent "$c" "$phase_file"
    say "Run cost \$$c - total spent \$$(spent)."
    grep -q "authentication_error\|invalid x-api-key\|credit balance is too low" "$log" && fail "API key or credit problem - see $log"
  done
  grep -q "^$marker" "$SPEC/PROGRESS.md" 2>/dev/null
}

phases=(1 2); [[ ${1:-} == 2 ]] && phases=(2)
ok1=0
if [[ ${phases[1]} == 1 ]]; then run_phase 1 "$AUTO/PHASE1_PROMPT.md" "$PHASE1_BUDGET_PER_RUN" PHASE1_DONE "$PHASE1_TOTAL" && ok1=1; else ok1=1; fi
if (( ok1 )); then
  run_phase 2 "$AUTO/PHASE2_PROMPT.md" "$PHASE2_BUDGET_PER_RUN" PHASE2_DONE "$PHASE2_TOTAL"
else
  say "Phase 1 not finished yet, so phase 2 was not started. Run this script again to continue phase 1."
fi

say "Finished. Total spent: \$$(spent). Progress: _design_spec/PROGRESS.md | screenshots: _design_spec/verification/ | APK: Build/Android/DominoSpark.apk"
osascript -e 'display notification "Claude run finished - see PROGRESS.md" with title "Domino Spark"' 2>/dev/null
print "Press Return to close."; read -r _
