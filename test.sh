#!/bin/sh
# Runs inside the sdk container: docker compose exec -T sdk sh /work/test.sh
# GUI 以外の部分のテスト (tests/LookMailAlt.Tests)
set -e
cd /work/tests/LookMailAlt.Tests
dotnet test -nologo "$@"
