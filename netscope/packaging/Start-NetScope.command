#!/bin/sh
cd "$(dirname "$0")" || exit 1
for interpreter in python3 /opt/homebrew/bin/python3 /usr/local/bin/python3 /usr/bin/python3; do
  if "$interpreter" -E -s -B -c 'import sys; sys.exit(sys.version_info < (3, 9))' 2>/dev/null; then
    exec "$interpreter" -E -s -B app/netcheck.py
  fi
done
echo "NetScope requires Python 3.9 or newer. See https://www.python.org/downloads/."
read -r unused
exit 1
