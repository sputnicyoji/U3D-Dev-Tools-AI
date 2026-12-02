#!/usr/bin/env sh
# Sync this skill into ~/.agents/skills/unity-ui-observe/ and ~/.claude/skills/unity-ui-observe/.
set -eu

SRC_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
TARGET_HOME=${1:-${HOME:-}}
if [ -z "$TARGET_HOME" ]; then
    echo "error: HOME is unset and no target home argument was supplied" >&2
    exit 1
fi

install_into() {
    dst_dir="$1/unity-ui-observe"
    rm -rf "$dst_dir"
    mkdir -p "$dst_dir/references"
    for f in SKILL.md client.py port_resolver.py evidence.py act.ps1 shot.ps1; do
        cp "$SRC_DIR/$f" "$dst_dir/$f"
    done
    if [ -d "$SRC_DIR/references" ]; then
        for f in "$SRC_DIR/references/"*; do
            [ -f "$f" ] || continue
            case "$(basename "$f")" in
                *.meta|*.pyc) continue ;;
            esac
            cp "$f" "$dst_dir/references/"
        done
    fi
    echo "installed: $dst_dir"
}

install_into "$TARGET_HOME/.agents/skills"
install_into "$TARGET_HOME/.claude/skills"
