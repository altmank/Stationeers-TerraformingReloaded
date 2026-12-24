"""Which files are the repository's, for check_repo.py: as git lists them, or, in a tree that lies there without git, by walking it.

The walk leaves out .git, bin, obj and what the root .gitignore names. It cannot know of a file that is ignored and was
added all the same; only git can.
"""
import fnmatch
import os
import shutil
import subprocess

NEVER = ('.git', 'bin', 'obj')


def has_git():
    """Whether git can answer for this very tree. A copy inside another repository has no .git of its own, and git would answer for that other one."""
    return os.path.exists('.git') and shutil.which('git') is not None


def ignore_rules(text):
    """The rules of a .gitignore as (parts of the pattern, anchored at the root, folders only)."""
    rules = []
    for line in text.splitlines():
        line = line.rstrip()
        if not line or line.startswith('#'):
            continue
        if line.startswith(('!', '\\')) or '**' in line:
            raise ValueError('.gitignore: "%s" is a form tools/ci/repo_files.py does not read' % line)
        body = line.strip('/')
        rules.append((body.split('/'), '/' in line.rstrip('/'), line.endswith('/')))
    return rules


def ignored(path, folder, rules):
    """Whether a rule names this path itself; what lies in an ignored folder is never walked to."""
    parts = path.split('/')
    for pattern, anchored, folders_only in rules:
        if folders_only and not folder:
            continue
        there = parts if anchored else parts[-1:]
        if len(there) == len(pattern) and all(fnmatch.fnmatchcase(p, q) for p, q in zip(there, pattern)):
            return True
    return False


def walk():
    rules = []
    if os.path.isfile('.gitignore'):
        with open('.gitignore', encoding='utf-8-sig') as f:
            rules = ignore_rules(f.read())
    found = []
    for folder, folders, files in os.walk('.'):
        base = os.path.relpath(folder, '.').replace(os.sep, '/')
        base = '' if base == '.' else base + '/'
        folders[:] = [d for d in folders if d not in NEVER and not ignored(base + d, True, rules)]
        found += [base + f for f in files if f != '.git' and not ignored(base + f, False, rules)]
    return sorted(found)


def repo_files():
    if has_git():
        return [f for f in subprocess.run(['git', 'ls-files'], capture_output=True, text=True, check=True).stdout.split('\n') if f]
    return walk()
