# The model tests that need no game: a synthetic fixture stands in for the game data the real run dumps.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("tr-fixture-" + [guid]::NewGuid().ToString("N") + ".json")
try {
    python (Join-Path $root "tools\ci\make_fixture.py") $fixture
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $env:TR_GAMEDATA = $fixture
    python (Join-Path $root "tools\ci\test_model.py")
    exit $LASTEXITCODE
}
finally { Remove-Item $fixture -ErrorAction SilentlyContinue }
