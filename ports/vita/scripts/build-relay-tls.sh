#!/usr/bin/env bash
set -euo pipefail

: "${VITASDK:?Set VITASDK to the installed VitaSDK directory}"
if [[ $# != 2 ]]; then
    echo "Usage: bash $0 /path/to/mbedtls-3.6.5.tar.bz2 /path/to/tls-build" >&2
    exit 2
fi
archive=$(realpath -- "$1")
mkdir -p -- "$2"
build=$(realpath -- "$2")
export PATH="$VITASDK/bin:$PATH"

expected=4a11f1777bb95bf4ad96721cac945a26e04bf19f57d905f241fe77ebeddf46d8
actual=$(sha256sum -- "$archive")
if [[ ${actual%% *} != "$expected" ]]; then
    echo "Unexpected Mbed TLS archive. Use the official 3.6.5 release tarball." >&2
    exit 1
fi
tar -xf "$archive" -C "$build"
source="$build/mbedtls-3.6.5"
original="$VITASDK/arm-vita-eabi/lib/libmbedtls.a"
output="$build/libmbedtls.a"
mapfile -t objects < <(arm-vita-eabi-ar t "$original" | awk '/^(ssl_|mps_|debug\.c)/')
if (("${#objects[@]}" == 0)); then
    echo "The VitaSDK archive is missing its TLS objects." >&2
    exit 1
fi
compiled=()
for object in "${objects[@]}"; do
    compiled+=("$build/$object")
    arm-vita-eabi-gcc -O2 -ffunction-sections -fdata-sections -DMBEDTLS_PSK_MAX_LEN=64 \
        -I"$VITASDK/arm-vita-eabi/include" -I"$source/include" -I"$source/library" \
        -c "$source/library/${object%.obj}" -o "$build/$object"
done
cp -- "$original" "$output"
arm-vita-eabi-ar rcs "$output" "${compiled[@]}"
printf '%s\n' "$output"
