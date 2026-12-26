#!/usr/bin/env sh
# Rebuilds the checked-in ../packed_guest.wasm, which PackedColumnTests loads.
set -e
cd "$(dirname "$0")"
# The contract the world `use`s / `include`s, resolved from wit/deps/.
mkdir -p wit/deps/tinyecs-mod
cp ../../../../src/TinyEcs.Bevy.Modding/abi/tinyecs-mod.wit wit/deps/tinyecs-mod/
cargo build --release --locked --target wasm32-wasip2
cp target/wasm32-wasip2/release/packed_guest.wasm ../packed_guest.wasm
