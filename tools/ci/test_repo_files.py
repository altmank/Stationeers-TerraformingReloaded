"""The repository rules on a copy of this tree, without git and with it: the same answers, and neither looks at build output.

Run from the repository root: python tools/ci/test_repo_files.py. Where git is not installed its half is left out, and says so.
"""
import os
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from repo_files import ignore_rules, ignored, repo_files, walk    # noqa: E402

failures = []


def check(name, condition, detail=''):
    print(('ok    ' if condition else 'FAIL  ') + name + (' : ' + detail if detail and not condition else ''))
    if not condition:
        failures.append(name)


def put(path, text='x\n'):
    os.makedirs(os.path.dirname(path) or '.', exist_ok=True)
    with open(path, 'w', encoding='utf-8') as f:
        f.write(text)


def rules(*arguments):
    """The FAIL lines of a run, or its error when it broke off."""
    run = subprocess.run([sys.executable, 'tools/ci/check_repo.py', *arguments], capture_output=True, text=True)
    fails = [line for line in run.stdout.splitlines() if line.startswith('FAIL')]
    return fails if run.returncode in (0, 1) and not run.stderr and bool(fails) == (run.returncode == 1) else ['BROKE OFF ' + run.stderr[-600:]]


def git(*arguments):
    subprocess.run(['git', *arguments], check=True, capture_output=True)


some = ignore_rules('# a comment\n\nbin/\n*.user\ntools/Balance/gamedata.json\ntools/results/\n')
for path, folder, expected in (('src/bin', True, True), ('src/bin', False, False), ('a/b.user', False, True), ('tools/Balance/gamedata.json', False, True),
                               ('other/gamedata.json', False, False), ('tools/results', True, True), ('x/tools/results', True, False), ('src/cabin', True, False)):
    check('.gitignore: %s%s is %s' % (path, '/' if folder else '', 'left out' if expected else 'kept'), ignored(path, folder, some) == expected)

LEAK = 'someone' + '@' + 'private.org\n'                          # in two pieces, so this file passes the rule itself
home, files = os.getcwd(), repo_files()
with tempfile.TemporaryDirectory() as folder:
    for f in files:
        os.makedirs(os.path.dirname(os.path.join(folder, f)), exist_ok=True)
        shutil.copyfile(f, os.path.join(folder, f))
    os.chdir(folder)
    try:
        # What a build and a game run leave behind, each of which would break a rule if it were looked at.
        for junk in ('src/bin/Release/Mod.dll', 'src/obj/a.txt', 'package/a.txt', 'reference/a.cs', 'tools/Balance/gamedata.json', 'tools/ci/__pycache__/a.txt'):
            put(junk, LEAK)
        check('without git the walk finds the files of the repository and no others', walk() == sorted(files), str(sorted(set(walk()) ^ set(files))[:8]))
        found = rules('--tree')
        check('without git the rules pass', not found, str(found))
        put('docs/leak.txt', LEAK)
        found = rules('--tree')
        check('without git an address in a file is found', len(found) == 1 and 'docs/leak.txt' in found[0], str(found))
        os.remove('docs/leak.txt')
        put('src/Mod.dll')
        found = rules('--tree')
        check('without git a binary beside the sources is found', len(found) == 1 and 'src/Mod.dll' in found[0], str(found))
        os.remove('src/Mod.dll')
        found = rules()
        check('without git the rule about commits fails, it is not passed over', len(found) == 1 and 'git is here' in found[0], str(found))

        if shutil.which('git') is None:
            print('not run: the half with git, which is not installed here')
        else:
            git('init', '-q')
            git('add', '.')
            check('with git its own list is used', sorted(repo_files()) == sorted(files))
            found = rules('--tree')
            check('with git the rules pass', not found, str(found))
            put('docs/leak.txt', LEAK)
            found = rules('--tree')
            check('with git a file that was not added is not looked at', not found, str(found))
            git('add', 'docs/leak.txt')
            found = rules('--tree')
            check('with git an address in an added file is found', len(found) == 1 and 'docs/leak.txt' in found[0], str(found))
            git('rm', '-q', '--cached', 'docs/leak.txt')
            git('add', '-f', 'reference/a.cs')
            found = rules('--tree')
            check('with git an ignored file added by force is found', any('ignored' in line for line in found), str(found))
    finally:
        os.chdir(home)

print('%d failed' % len(failures) if failures else 'all passed')
sys.exit(1 if failures else 0)
