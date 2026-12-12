"""Check the 100-character source limit; never rewrite application files or resources."""
from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
SUFFIXES = {
    ".py", ".cs", ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".kt", ".kts",
    ".java", ".swift", ".ps1", ".sh", ".cmd", ".bat", ".css", ".html",
}
EXCLUDED_PARTS = {
    ".git", "node_modules", "bin", "obj", "dist", "work", "outputs", "artifacts",
    "evidence", "tmp", "backup-output", "test-artifacts", "__pycache__",
}
GENERATED = {"next-env.d.ts", "worker-configuration.d.ts", "gradlew", "gradlew.bat"}


def source_files():
    """Include tracked and unignored authored sources, excluding declared generated/vendor paths."""
    git = shutil.which("git")
    if git is None:
        raise RuntimeError("Git is required to enumerate maintained source files.")
    result = subprocess.run(  # noqa: S603 - resolved Git path, fixed read-only arguments
        [git, "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
        cwd=ROOT, check=True, stdout=subprocess.PIPE,
    )
    for name in sorted(set(result.stdout.decode("utf-8").split("\0"))):
        path = ROOT / name
        if not path.is_file() or path.suffix not in SUFFIXES:
            continue
        if EXCLUDED_PARTS.intersection(path.relative_to(ROOT).parts) or path.name in GENERATED:
            continue
        if name.startswith(("public/ort/", "native/shared/", "native/windows/Assets/")):
            continue
        yield path


def main():
    """Report physical source lines, including strings and comments; docs/config are not targets."""
    checked = 0
    failures = []
    for path in source_files():
        checked += 1
        for number, line in enumerate(path.read_text("utf-8-sig").splitlines(), 1):
            if len(line) > 100:
                failures.append(f"{path.relative_to(ROOT)}:{number}: {len(line)} characters")
    print(f"Checked {checked} source files; {len(failures)} width violations.")
    for failure in failures:
        print(failure)
    return bool(failures)


if __name__ == "__main__":
    raise SystemExit(main())
