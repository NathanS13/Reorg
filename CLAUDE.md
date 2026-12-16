# CLAUDE.md

@AGENTS.md

## Claude-specific
- Prefer the repo scripts in `scripts/` for build, test and run once they exist.
- After a commit through the device shell, delete leftover git lock files: `find .git -name "*.lock" -o -name "tmp_obj_*" | xargs -r rm -f`.
