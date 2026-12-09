"""Build the v9 Vita port from local inputs on a fresh workstation."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import BadZipFile, ZipFile

from importlib import import_module


PORT = Path(__file__).resolve().parent.parent
RADICAL_BASE = "09aece09a24e89473d612cb28740c04187134100"
DN2CPP_BASE = "3b0e3120ad13f2494f74ad3c3caa4a84843e0312"
CHECKSUMS = json.loads((PORT / "input-checksums.json").read_text(encoding="utf-8"))


def call(*args, **kwargs):
    subprocess.run([os.fspath(arg) for arg in args], check=True, **kwargs)


def require(path):
    if not path.exists():
        raise ValueError(f"Missing input: {path}")
    return path


def path_arg(value):
    return Path(value).expanduser().resolve()


def apply_patch(checkout, base, patch):
    git = ["git", "-C", os.fspath(checkout)]
    head = subprocess.check_output([*git, "rev-parse", "HEAD"], text=True).strip()
    if head != base:
        raise ValueError(f"{checkout} must be checked out at {base}, got {head}")
    reverse_check = subprocess.run(
        [*git, "apply", "--reverse", "--check", os.fspath(patch)], capture_output=True
    )
    if reverse_check.returncode:
        call(*git, "apply", "--check", patch)
        call(*git, "apply", patch)
    print(f"Prepared {checkout}")


def prepare_engine(args):
    apply_patch(args.radical, RADICAL_BASE, PORT / "engine/radical-v9.patch")
    patch = args.radical / "tools/dn2cpp-radical/dn2cpp-radical.patch"
    apply_patch(args.dn2cpp, DN2CPP_BASE, patch)


def export_aot(args):
    pack = PORT / "gamepack"
    for project in ("DnHttp", "DnZlib", "DnBrotli"):
        csproj = args.dn2cpp / f"internal/{project}/src/{project}/{project}.csproj"
        driver = args.radical / "tools/dn2cpp-radical/bin/Release/net11.0"
        call(args.dotnet, "build", require(csproj), "-c", "Release", "-o", driver,
             "-nodeReuse:false", "-p:UseSharedCompilation=false")
    call(sys.executable, "-I", args.radical / "tools/recovered/build.py",
         "--pack", pack, "--game", args.mono, "--work", args.work, "--arch", "armv7",
         "--cecil", args.cecil, "--schemas", args.schemas, "--dotnet", args.dotnet,
         "--dn2cpp", args.dn2cpp, "--preserve-list", pack / "preserve-online.txt",
         "--preserve-list", pack / "preserve-ugs-json.txt", "--link-xml", pack / "preserve-ugs-json.xml",
         "recover", "repair", "link", "il2cpp", "package")
    print(f"AOT package: {args.work / 'recovered-build/armv7-dn2cpp'}")


def validate_aot(source):
    require(source / "radical-game.txt")
    for name, expected in CHECKSUMS["aot_cpp_normalized"].items():
        text = require(source / "cpp" / name).read_text(encoding="utf-8")
        if hashlib.sha256(text.encode("utf-8")).hexdigest() != expected:
            raise ValueError(f"{name} differs from the original v9 AOT input")


def prepare_aot(source, destination):
    validate_aot(source)
    settings = import_module("apply-vita-settings-aot")
    carry = import_module("apply-v9-carry-aot")
    changes = {
        "generated_b7.cpp": settings.settings,
        "generated_b9.cpp": carry.carry_patch,
        "generated_b11.cpp": settings.device_preferences,
        "generated_b60.cpp": settings.dropdowns,
    }
    destination.parent.mkdir(parents=True, exist_ok=True)
    if not destination.exists():
        with tempfile.TemporaryDirectory(dir=destination.parent) as temp:
            staged = Path(temp) / "game"
            shutil.copytree(source, staged)
            for name, transform in changes.items():
                text = (source / "cpp" / name).read_text(encoding="utf-8")
                (staged / "cpp" / name).write_text(transform(text), encoding="utf-8", newline="\n")
            staged.rename(destination)
    else:
        for name, transform in changes.items():
            text = (source / "cpp" / name).read_text(encoding="utf-8")
            if (destination / "cpp" / name).read_text(encoding="utf-8") != transform(text):
                raise ValueError(f"Staged AOT files differ. Choose a new build directory: {destination}")
    print(f"Prepared AOT sources: {destination}")


def package(eboot, template, output):
    if template == output:
        raise ValueError("Choose an output path distinct from the VPK template")
    with eboot.open("rb") as stream:
        if stream.read(4) != b"SCE\0":
            raise ValueError(f"Not a Vita SELF executable: {eboot}")
    output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(template) as original, tempfile.TemporaryDirectory(dir=output.parent) as temp:
        expected = CHECKSUMS["vpk_runtime_files"]
        if set(original.namelist()) != {"eboot.bin", *expected} or len(original.namelist()) != len(expected) + 1:
            raise ValueError("The template must be an original OverSmithed 3D Vita v8 or v9 VPK")
        staged = Path(temp) / "package.vpk"
        with ZipFile(staged, "w") as archive:
            for entry in original.infolist():
                if entry.filename == "eboot.bin":
                    data = eboot.read_bytes()
                else:
                    data = original.read(entry)
                    if hashlib.sha256(data).hexdigest() != expected[entry.filename]:
                        raise ValueError(f"Unexpected template data: {entry.filename}")
                archive.writestr(entry, data)
        with ZipFile(staged) as archive:
            if bad := archive.testzip():
                raise ValueError(f"Invalid VPK entry: {bad}")
        staged.replace(output)
    print(f"Built {output}")


def build(args):
    sdk = require(args.sdk)
    game = args.work / "game"
    prepare_aot(args.aot, game)
    native = args.work / "native"
    env = dict(os.environ, VITASDK=os.fspath(sdk))
    env["PATH"] = f"{sdk / 'bin'}{os.pathsep}{env['PATH']}"
    configure = [
        "cmake", "-S", args.radical, "-B", native, "-G", "Ninja",
        f"-DCMAKE_TOOLCHAIN_FILE={require(sdk / 'share/vita.toolchain.cmake')}",
        "-DCMAKE_BUILD_TYPE=Release", "-DCMAKE_POLICY_VERSION_MINIMUM=3.5", "-DBUILD_TESTING=OFF",
        f"-DDN2CPP_ROOT={args.dn2cpp}", f"-DRADICAL_BULLET_ROOT={args.bullet}",
        f"-DRADICAL_VITA_GAME={game}", f"-DRADICAL_VITA_PORT_CMAKE={PORT / 'native/radical-port.cmake'}",
        "-DRADICAL_VITA_LTO=OFF", "-DRADICAL_DN2CPP_OPT=-O1", "-DRADICAL_VITA_HTTP=ON",
        f"-DRADICAL_VITA_MBEDTLS_LIBRARY={require(args.mbedtls_library)}",
        "-DRADICAL_VITA_TEST_CONTROLS=OFF",
    ]
    call(*configure, *args.cmake_arg, env=env)
    call("cmake", "--build", native, "--parallel", str(args.jobs), "--target", "eboot.bin", env=env)
    package(native / "eboot.bin", args.template, args.output)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    commands = cli.add_subparsers(dest="command", required=True)
    setup = commands.add_parser("prepare-engine", help="Apply the patches to the pinned Git checkouts")
    code = commands.add_parser("export-aot", help="Transpile a matching Windows Mono game export")
    vita = commands.add_parser("build", help="Build and package the Vita executable under Linux or WSL")
    pack = commands.add_parser("package", help="Package an already built Vita executable")
    aot = commands.add_parser("prepare-aot", help="Validate and stage the generated code overlays")
    for sub in (setup, code, vita):
        for flag in ("radical", "dn2cpp"):
            sub.add_argument(f"--{flag}", required=True, type=path_arg)
    for flag in ("mono", "cecil", "schemas", "work"):
        code.add_argument(f"--{flag}", required=True, type=path_arg)
    code.add_argument("--dotnet", default="dotnet")
    for flag in ("sdk", "bullet", "aot", "work", "mbedtls-library"):
        vita.add_argument(f"--{flag}", required=True, type=path_arg)
    for sub in (vita, pack):
        sub.add_argument("--template", required=True, type=path_arg)
        sub.add_argument("--output", required=True, type=path_arg)
    vita.add_argument("--jobs", type=int, default=4)
    vita.add_argument("--cmake-arg", action="append", default=[])
    pack.add_argument("--eboot", required=True, type=path_arg)
    aot.add_argument("--source", required=True, type=path_arg)
    aot.add_argument("--destination", required=True, type=path_arg)
    args = cli.parse_args()
    if args.command == "package":
        package(args.eboot, args.template, args.output)
    elif args.command == "prepare-aot":
        prepare_aot(args.source, args.destination)
    else:
        {"prepare-engine": prepare_engine, "export-aot": export_aot, "build": build}[args.command](args)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, BadZipFile, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
