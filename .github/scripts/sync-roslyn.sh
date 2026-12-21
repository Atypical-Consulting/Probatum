#!/usr/bin/env bash
# Merges a commit of dotnet/roslyn (by default upstream/main) into the current branch, and commits the merge.
#
# .github belongs to Probatum: the merge keeps our version of every file there, and drops the files that Roslyn adds. A workflow of
# Roslyn is therefore never enabled here, and the merge never changes a workflow, which the token of GitHub Actions cannot push.
#
# Exit codes: 0 when the branch contains the commit (merged now or before), 1 when the merge has conflicts. The conflicting files are
# printed, and the merge is aborted.
set -euo pipefail

upstream="${1:-upstream/main}"
before="$(git rev-parse HEAD)"

if git merge-base --is-ancestor "$upstream" HEAD; then
  echo "The branch already contains $upstream."
  exit 0
fi

sha="$(git rev-parse --short=11 "$upstream")"
git merge --no-ff --no-commit "$upstream" > /dev/null 2>&1 || true

git ls-files -- .github | sort -u | while read -r file; do
  if ! git cat-file -e "$before:$file" 2> /dev/null; then
    git rm -q -f -- "$file"
  fi
done
git checkout "$before" -- .github

conflicts="$(git diff --name-only --diff-filter=U)"
if [ -n "$conflicts" ]; then
  echo "The merge of dotnet/roslyn@$sha has conflicts:"
  echo "$conflicts"
  git merge --abort
  exit 1
fi

git diff --quiet "$before" -- .github
git commit -q --no-verify -m "deps(roslyn): merge dotnet/roslyn@$sha" -m "The weekly merge of the main branch of Roslyn (.github/workflows/sync-roslyn.yml)."
echo "Merged dotnet/roslyn@$sha."
