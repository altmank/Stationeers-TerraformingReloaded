"""What model-tests.ps1 does, without PowerShell: the model tests on a made-up fixture, no game data.

Run: python3 tools/tests/model_tests.py. With --without-solver it leaves out the checks that need numpy and scipy.
"""
import os
import subprocess
import sys
import tempfile

ci = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ci')
with tempfile.TemporaryDirectory() as folder:
    fixture = os.path.join(folder, 'fixture.json')
    subprocess.run([sys.executable, os.path.join(ci, 'make_fixture.py'), fixture], check=True)
    sys.exit(subprocess.run([sys.executable, os.path.join(ci, 'test_model.py'), *sys.argv[1:]], env={**os.environ, 'TR_GAMEDATA': fixture}).returncode)
