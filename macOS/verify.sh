#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p build
# Use the same source, changing only the HTTPS port for the isolated fixture.
sed 's@ip+(pair==nil@ip+":18443"+(pair==nil@' Core.swift > build/TestCore.swift
xcrun swiftc -swift-version 5 -parse-as-library build/TestCore.swift BridgeTest.swift -o build/bridge-test
openssl req -x509 -newkey rsa:2048 -nodes -subj /CN=localhost -days 1 -keyout build/key.pem -out build/test.pem 2>/dev/null
python3 Mock.py &
pid=$!
trap 'kill "$pid" || true; rm -f build/key.pem build/test.pem' EXIT
for i in {1..15}; do
  if curl -ksSf -X POST -d "{}" https://127.0.0.1:18443/api >/dev/null; then break; fi
  sleep 1
done
curl -ksSf -X POST -d "{}" https://127.0.0.1:18443/api >/dev/null
build/bridge-test
