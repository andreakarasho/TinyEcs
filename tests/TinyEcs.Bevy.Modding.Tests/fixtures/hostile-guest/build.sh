#!/usr/bin/env sh
# Rebuilds the checked-in ../hostile_guest.wasm, which HostileModTests loads.
set -e
cd "$(dirname "$0")"
# The contract the world `use`s / `include`s, resolved from wit/deps/.
mkdir -p wit/deps/tinyecs-mod
cp ../../../../src/TinyEcs.Bevy.Modding/abi/tinyecs-mod.wit wit/deps/tinyecs-mod/
cargo build --release --locked --target wasm32-wasip2
cp target/wasm32-wasip2/release/hostile_guest.wasm ../hostile_guest.wasm
