#!/bin/sh
# Runs inside the sdk container. Output: /work/dist/LookMailAlt.exe
set -e
cd /work/src/LookMailAlt
dotnet publish -c Release -o /work/dist -nologo "$@"
