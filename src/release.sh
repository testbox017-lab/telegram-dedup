#!/usr/bin/env bash
# Выпуск: берёт .exe, который GitHub Actions собрал и проверил для текущего коммита main, и кладёт его в открытое хранилище обновлений.
# Туда попадают только .exe, update.json и README.
set -euo pipefail
cd "$(dirname "$0")/.."
SRC=testbox017-lab/telegram-dedup DST=testbox017-lab/telegram-dedup-updates
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/App/App.csproj)
[ -z "$(git status --porcelain)" ] || { echo "Есть незагруженные правки"; exit 1; }
RUN=$(gh run list -R $SRC -b main -c "$(git rev-parse HEAD)" --json databaseId,conclusion -q '[.[]|select(.conclusion=="success")][0].databaseId')
[ -n "$RUN" ] || { echo "Для этого коммита нет успешной сборки"; exit 1; }
TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT
gh run download "$RUN" -R $SRC -n TelegramDedup -D "$TMP/exe"
gh repo clone $DST "$TMP/dst" -- -q
FILE=TelegramDedup-$VERSION.exe
[ ! -e "$TMP/dst/$FILE" ] || { echo "Версия $VERSION уже выпущена"; exit 1; }
cp "$TMP/exe/TelegramDedup.exe" "$TMP/dst/$FILE"
printf '{"version":"%s","file":"%s","sha256":"%s"}\n' "$VERSION" "$FILE" "$(sha256sum "$TMP/dst/$FILE" | cut -d' ' -f1)" > "$TMP/dst/update.json"
cd "$TMP/dst"
git config user.name testbox017-lab
git config user.email 356609369+testbox017-lab@users.noreply.github.com
git add "$FILE" update.json
git commit -qm "Версия $VERSION"
git push -q origin HEAD:main
echo "Выпущена версия $VERSION"
