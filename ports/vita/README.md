# OverSmithed 3D Vita v9

This directory contains the v9 port for PS Vita. The Vita title ID is **OSVT30001**.

- [engine/](engine/) contains the Radical changes as a source patch based on `09aece0`.
- [gamepack/](gamepack/) contains the OverSmithed Mono conversion manifest and managed passes.
- [native/](native/) contains the OverSmithed tile-grid configuration and native transport adapter.
- [scripts/](scripts/) contains the AOT overlays and build scripts. [replays/](replays/) contains input for the carry-and-stop and furnace smoke tests.

## Inputs and tools

| Input | Required version or source |
| --- | --- |
| Windows Mono player | The v9 Windows x64 Mono export of OverSmithed built with Unity **6000.6.6f1**. Keep `OverSmithed.exe` and the entire `OverSmithed_Data` directory together. The game pack checks 174 managed assemblies by SHA-256. |
| AOT package | An existing, **unpatched** v9 dn2cpp package can replace the Windows conversion step. It must contain `cpp/` and `radical-game.txt`. |
| VPK template | Your local OverSmithed 3D Vita **v8 or v9** VPK. The packager uses its original Unity data, Hangul atlas, shader programs, shader cache, schema, and LiveArea entries. It checks every reused entry by SHA-256. |
| Windows conversion tools | Python 3.11 or newer, .NET SDK **11.0.100**, the Windows .NET Framework C# compiler, and `Mono.Cecil.dll` from `lib/net40` in [Mono.Cecil 0.10.0-beta6](https://www.nuget.org/packages/Mono.Cecil/0.10.0-beta6). |
| Native build tools | Linux or WSL 2, Python 3.11 or newer, CMake 3.31 or newer, Ninja, and [VitaSDK](https://vitasdk.org/) with the Vita GCC **15.2** toolchain and VitaSDK libraries for curl with Mbed TLS, zlib, and Zstandard. |
| TLS source | The official [Mbed TLS 3.6.5 release tarball](https://github.com/Mbed-TLS/mbedtls/releases/download/mbedtls-3.6.5/mbedtls-3.6.5.tar.bz2). The build script checks its SHA-256 before extraction. |

Keep local inputs and build output outside Git. This port directory contains source and checksums. Game data, font textures, shader blobs, generated AOT C++, VPKs, and toolchain binaries are supplied locally.

The current OverSmithed `main` has newer game code than the v9 export. A fresh export must match the manifest in [gamepack/game-pack.json](gamepack/game-pack.json) and the AOT input checks in [input-checksums.json](input-checksums.json). Keep a copy of the original v9 Mono export or the original unpatched AOT package when moving to a new machine.

## 1. Check out and patch the engines

Clone the port branch. Sparse checkout limits the checkout to the port directory and top-level files.

```sh
git clone --filter=blob:none --sparse --single-branch --branch port/v9 \
  https://github.com/AymericBretin/OverSmithed.git
git -C OverSmithed sparse-checkout set ports/vita
```

Clone the dependencies beside `OverSmithed/` and pin their revisions.

```sh
git clone https://github.com/xob0t/radical.git radical
git -C radical checkout --detach 09aece09a24e89473d612cb28740c04187134100
git clone https://github.com/takuma-komatsu/dn2cpp.git dn2cpp
git -C dn2cpp checkout --detach 3b0e3120ad13f2494f74ad3c3caa4a84843e0312
git clone https://github.com/bulletphysics/bullet3.git bullet3
git -C bullet3 checkout --detach 2c204c49e56ed15ec5fcfa71d199ab6d6570b3f5

python OverSmithed/ports/vita/scripts/build_v9.py prepare-engine \
  --radical radical --dn2cpp dn2cpp
```

Use these same patched source trees from Windows and WSL. The script applies [the Radical patch](engine/radical-v9.patch) and the dn2cpp patch pinned by Radical.

## 2. Convert the game assemblies on Windows

Skip this step if you have the unpatched v9 AOT package. To prepare the type trees for conversion, extract `typetrees/6000.6.6f1.bin` from your local VPK template into `local-inputs/schemas/`. Use the following layout beside the checkouts.

```text
local-inputs/
  windows-mono/
    OverSmithed.exe
    OverSmithed_Data/
  cecil/Mono.Cecil.dll
  schemas/6000.6.6f1.bin
  OverSmithed-3D-Vita-v8.vpk
  mbedtls-3.6.5.tar.bz2
```

In PowerShell, from the directory containing the checkouts:

```powershell
python OverSmithed/ports/vita/scripts/build_v9.py export-aot `
  --radical radical --dn2cpp dn2cpp `
  --mono local-inputs/windows-mono `
  --cecil local-inputs/cecil/Mono.Cecil.dll `
  --schemas local-inputs/schemas `
  --work local-build/v9-aot
```

This builds the managed shims, validates and repairs the Mono assemblies, and transpiles them for ARMv7 with dn2cpp. The resulting input for the native step is `local-build/v9-aot/recovered-build/armv7-dn2cpp`.

## 3. Build the Vita executable and package it

Run from Linux or WSL in the directory containing the checkouts. Set `VITASDK` to your VitaSDK installation. Use the Linux filesystem for `VITA_BUILD` if you are using WSL. The generated C++ and intermediate objects require several GB.

```sh
export VITASDK=/opt/vitasdk
VITA_BUILD="$HOME/oversmithed-v9-build"
PORT=OverSmithed/ports/vita
AOT_PACKAGE=local-build/v9-aot/recovered-build/armv7-dn2cpp
TEMPLATE=local-inputs/OverSmithed-3D-Vita-v8.vpk

bash "$PORT/scripts/build-relay-tls.sh" \
  local-inputs/mbedtls-3.6.5.tar.bz2 "$VITA_BUILD/tls"

python3 "$PORT/scripts/build_v9.py" build \
  --radical radical --dn2cpp dn2cpp --bullet bullet3 \
  --sdk "$VITASDK" --mbedtls-library "$VITA_BUILD/tls/libmbedtls.a" \
  --aot "$AOT_PACKAGE" --template "$TEMPLATE" \
  --work "$VITA_BUILD" --jobs 4 \
  --output "$VITA_BUILD/OverSmithed-3D-Vita-v9.vpk"
```

The script stages the AOT package, applies the settings and carried-item overlays, compiles the Vita executable, and validates the resulting VPK. A fresh build creates its own CMake cache and compiles its own `libradical_game_code.a` in the build directory. Change `--jobs` to fit the available memory. If the checksum check reports a different generated file, restore the matching v9 input before rebuilding.

## Smoke test

Run the resulting VPK in Vita3K or install it with VitaShell. Check that boot reaches the menu, then enter a local game through the world map. Pick up ore, walk, and stop while carrying it. The pickup animation should play once. After pickup, the ore should move and stop with the player.

The replay files used for v9 exercise pickup, walking, stopping, furnace heating, and fire. They use the port's fixed-step input script format. Device frame rate and interoperability with PC room codes require separate hardware and online testing.

## Credits

The Radical and dn2cpp MIT notices are retained in [engine/](engine/). OverSmithed's existing game and asset terms apply to the local game inputs.
