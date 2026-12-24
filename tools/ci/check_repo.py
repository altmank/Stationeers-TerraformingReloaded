"""Checks that need neither the game nor a build. Run from the repository root.

    python tools/ci/check_repo.py
    python tools/ci/check_repo.py --tree    the files alone, not the commits; works without git too

  - the version is the same in the project file, the plugin and About.xml, and the changelog has it;
  - About.xml and the curves embedded in Climate.cs are well-formed XML with the blocks the mod needs;
  - the constants of the temperature rule are the same in Climate.cs and tools/Balance/planet.py,
    so the simulator that the design is tested in cannot drift from the mod;
  - the pressure ceiling, the one setting that deletes a player's air, can still only be switched
    on from the three places allowed to, and the config editor's bounds and the settings-file check
    are the same declaration;
  - every relative link in the docs resolves, and every file build.ps1 ships exists;
  - nothing that must stay out of a public repository is tracked: game data, game or mod binaries,
    decompiled code, anything locally ignored or excluded, an email address; and every commit carries a
    noreply identity.
"""
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

problems = []


def read(path):
    with open(path, encoding='utf-8-sig') as f:
        return f.read()


def need(condition, message):
    print(('ok    ' if condition else 'FAIL  ') + message)
    if not condition:
        problems.append(message)


# ---- versions -------------------------------------------------------------------------------------
found = {
    'csproj': re.search(r'<Version>([^<]+)</Version>', read('src/TerraformingReloaded.csproj')),
    'plugin': re.search(r'PluginVersion\s*=\s*"([^"]+)"', read('src/Plugin.cs')),
    'About.xml': re.search(r'<Version>([^<]+)</Version>', read('About/About.xml')),
}
versions = {k: (m.group(1) if m else None) for k, m in found.items()}
need(len(set(versions.values())) == 1 and None not in versions.values(), 'one version everywhere: %s' % versions)
version = versions['plugin']
need(re.search(r'^## ' + re.escape(version or '?') + r'\b', read('CHANGELOG.md'), re.M) is not None, 'CHANGELOG.md has a section for %s' % version)

# ---- XML ------------------------------------------------------------------------------------------
try:
    about = ET.fromstring(read('About/About.xml'))
    need(all(about.find(tag) is not None and (about.find(tag).text or '').strip() for tag in ('Name', 'Author', 'Version', 'Description')),
         'About.xml has a name, author, version and description')
    description = (about.find('Description').text or '') if about.find('Description') is not None else ''
    need(len(description) < 8000, 'About.xml description is under the Workshop limit of 8000 characters (%d)' % len(description))
    changelog = (about.find('ChangeLog').text or '').strip() if about.find('ChangeLog') is not None else ''
    need(changelog.splitlines()[:1] == ['v' + (version or '?')], 'About.xml <ChangeLog> starts with this version, v%s' % version)
except ET.ParseError as e:
    need(False, 'About.xml parses: %s' % e)

climate = read('src/Patching/Climate.cs')
embedded = re.search(r'DefaultCurvesXml = @"(.*?)";', climate, re.S)
need(embedded is not None, 'Climate.cs embeds default curves')
if embedded:
    try:
        curves = ET.fromstring(embedded.group(1).replace('""', '"').split('?>', 1)[1])
        for block in ('GHGTemperatureOffset', 'DensityOffset'):
            for part in ('Day', 'Night'):
                keys = curves.findall('%s/%s/Key' % (block, part))
                need(len(keys) >= 1 and all(k.get('Time') is not None and k.get('Value') is not None for k in keys),
                     'default curves: %s %s has keys with Time and Value' % (block, part))
    except (ET.ParseError, IndexError) as e:
        need(False, 'embedded default curves parse: %s' % e)

# ---- the mod and the simulator share the rule's constants -----------------------------------------------
planet = read('tools/Balance/planet.py')
pairs = {
    'AnchorAlbedo': r'ANCHOR_ALBEDO\s*=\s*([0-9.]+)',
    'AnchorIndexFrom': r'ANCHOR_INDEX_FROM, ANCHOR_INDEX_FULL\s*=\s*([0-9.]+)',
    'AnchorIndexFull': r'ANCHOR_INDEX_FROM, ANCHOR_INDEX_FULL\s*=\s*[0-9.]+,\s*([0-9.]+)',
    'AnchorMaxGain': r'ANCHOR_MAX_GAIN\s*=\s*([0-9.]+)',
}
for name, pattern in pairs.items():
    cs = re.search(r'const double ' + name + r'\s*=\s*([0-9.]+)', climate)
    py = re.search(pattern, planet)
    need(cs is not None and py is not None and float(cs.group(1)) == float(py.group(1)),
         '%s is the same in Climate.cs and planet.py (%s, %s)' % (name, cs and cs.group(1), py and py.group(1)))
need('278.6' in climate and '278.6' in planet, 'both use the same equilibrium constant')

# ---- a pressure ceiling can only be switched on from the two places allowed to ---------------------------
# The ceiling is the one setting that deletes a player's air for good and saves the loss, so it fails
# closed: a LOADED world's ceiling comes out of that world's own settings file or out of the console
# verb, a world being CREATED takes the config's, and every other path leaves it off. That is enforced
# in the code by Effective.MaxPressureKPa being a private field with a getter and three named
# mutators, so no other assignment compiles at all. This pins the callers of those three, so a later
# edit cannot quietly add a fourth caller in a path that is not one of the three cases.
SOURCES = [os.path.join(r, f) for r, _, fs in os.walk('src') for f in fs if f.endswith('.cs')]
ALLOWED_CEILING_CALLS = {
    'Effective.CeilingFromWorldFile': {'src/Patching/Sidecar.cs': 1},
    'Effective.CeilingForNewWorld': {'src/Patching/Sidecar.cs': 1},
    'Effective.CeilingByConsoleCommand': {'src/TerraformCommand.cs': 1},
}
for call, expected in ALLOWED_CEILING_CALLS.items():
    seen = {}
    for path in SOURCES:
        count = read(path).count(call + '(')
        if count:
            seen[os.path.normpath(path).replace('\\', '/')] = count
    need(seen == expected, '%s is called only where it may be: %s (expected %s)' % (call, seen or '{}', expected))
# Nothing may assign the field directly; it has no setter, so this is documentation of intent that
# also catches someone reopening it.
assigners = [p for p in SOURCES if re.search(r'Effective\.MaxPressureKPa\s*=[^=]', read(p))]
need(not assigners, 'nothing assigns Effective.MaxPressureKPa directly %s' % (assigners or ''))
need(re.search(r'private static double\?\s+_maxPressureKPa;', read('src/Settings.cs')) is not None
     and re.search(r'public static double\?\s+MaxPressureKPa\s*=>\s*_maxPressureKPa;', read('src/Settings.cs')) is not None,
     'the pressure ceiling is a private field with a read-only property')
# The same rule for the second setting that deletes gas: whether gas released in space is deleted.
ALLOWED_SPACE_CALLS = {
    'Effective.SpaceDeletionFromWorldFile': {'src/Patching/Sidecar.cs': 1},
    'Effective.SpaceDeletionForNewWorld': {'src/Patching/Sidecar.cs': 1},
    'Effective.SpaceDeletionByConsoleCommand': {'src/TerraformCommand.cs': 1},
}
for call, expected in ALLOWED_SPACE_CALLS.items():
    seen = {}
    for path in SOURCES:
        count = read(path).count(call + '(')
        if count:
            seen[os.path.normpath(path).replace('\\', '/')] = count
    need(seen == expected, '%s is called only where it may be: %s (expected %s)' % (call, seen or '{}', expected))
assigners = [p for p in SOURCES if re.search(r'Effective\.SpaceDeletesGas\s*=[^=]', read(p))]
need(not assigners, 'nothing assigns Effective.SpaceDeletesGas directly %s' % (assigners or ''))
need(re.search(r'private static volatile bool\s+_spaceDeletesGas;', read('src/Settings.cs')) is not None
     and re.search(r'public static bool\s+SpaceDeletesGas\s*=>\s*_spaceDeletesGas;', read('src/Settings.cs')) is not None,
     'deleting gas released in space is a private field with a read-only property')
# The reset to stock zeroes the lost-to-space total, inside the tank lock with the rest of the reset,
# and nothing else does; the world's setting is left alone, as reset leaves every world setting.
forget = {}
for path in SOURCES:
    count = read(path).count('Space.ForgetLosses(')
    if count:
        forget[os.path.normpath(path).replace('\\', '/')] = count
need(forget == {'src/Patching/Planet.cs': 1}, 'Space.ForgetLosses is called only by the reset: %s' % (forget or '{}'))
reset_body = re.search(r'public static string ResetToShipped\(\).*?UnderTankLock\(\(\) =>\s*\{(.*?)\}\);', read('src/Patching/Planet.cs'), re.S)
need(reset_body is not None and 'Space.ForgetLosses();' in reset_body.group(1),
     'the reset zeroes the lost-to-space total under the tank lock')
need(re.search(r'Effective\.\w+\(', reset_body.group(1) if reset_body else '') is None,
     'the reset leaves every world setting alone, SpaceDeletesGas included')
# The planet's fire runs once per planet tick, from the upkeep, under the tank lock, before the
# pressure ceiling; a second call site would burn twice a tick. The reset puts the fire out inside the
# same lock as the rest of the reset.
fire = {}
for path in SOURCES:
    count = read(path).count('PlanetCombustion.Upkeep(')
    if count:
        fire[os.path.normpath(path).replace('\\', '/')] = count
need(fire == {'src/Patching/Guards.cs': 1}, 'PlanetCombustion.Upkeep is called once, from Guards.Upkeep: %s' % (fire or '{}'))
upkeep = re.search(r'private static void Upkeep\(\)(.*?)\n        \}', read('src/Patching/Guards.cs'), re.S)
need(upkeep is not None and 0 <= upkeep.group(1).find('PlanetCombustion.Upkeep(') < upkeep.group(1).find('Effective.MaxPressureKPa'),
     'the planet burns before the pressure ceiling trims the tank')
need(reset_body is not None and 'PlanetCombustion.ForgetFire();' in reset_body.group(1),
     'the reset puts the planet fire out and zeroes its heat under the tank lock')
need('Limits.PlanetFireHeatJoules' in read('src/Patching/Sidecar.cs'), 'the recorded fire heat is checked against Limits')
# The mod writes its log through Log, which the plugin points at BepInEx's logger. BepInEx keeps
# Unity's own log out of LogOutput.log by default ([Logging.Disk] WriteUnityLog = false) and, in batch
# mode, keeps its own lines out of Unity's log, so a line written with UnityEngine.Debug is missing
# from the log players send and from the one the harnesses read.
unity_logged = sorted(os.path.normpath(p).replace('\\', '/') for p in SOURCES if re.search(r'\bDebug\.Log\w*\(', read(p)))
need(not unity_logged, 'the mod logs only through Log, never UnityEngine.Debug %s' % (unity_logged or ''))

# Every patch is put on by hand; a [HarmonyPatch] label on a patch body only says, for whoever reads or
# checks the sources, which game method it is for. So a label has to name what its harmony.Patch call is given.
METHOD = r'(?:nameof\((?:[\w.]+\.)?(\w+)\)|"(\w+)")'
given, labels = {}, {}
for path in SOURCES:
    text, owner = read(path), os.path.splitext(os.path.basename(path))[0]
    for call in re.finditer(r'harmony\.Patch\((?:Need\()?(\w+)\)?,([^;]*);', text):
        before = text[:call.start()]
        found = re.findall(r'MethodInfo ' + call.group(1) + r' = (?:Need\()?AccessTools\.DeclaredMethod\((?:typeof\(([\w.]+)\)|(\w+)), ' + METHOD, before)
        if not found:   # the one target a method of its own works out (PlanetCombustion.CheckShape)
            found = re.findall(r'MethodInfo ' + call.group(1) + r' = AccessTools\.DeclaredMethod\((?:typeof\(([\w.]+)\)|(\w+)), ' + METHOD, text)
        if not found:
            continue
        kind, local, named, literal = found[-1]
        if local:
            kind = (re.findall(r'Type ' + local + r' = typeof\(([\w.]+)\)', before) or ['?'])[-1]
        for body in re.findall(r'nameof\(((?:\w+\.)?\w+)\)', call.group(2)):
            given[body if '.' in body else owner + '.' + body] = kind.split('.')[-1] + '.' + (named or literal)
    for label in re.finditer(r'\[HarmonyPatch\(typeof\((\w+)\), ' + METHOD + r'\)\]\s*(?:public|private|internal) static [\w<>.]+ (\w+)\(', text):
        labels[owner + '.' + label.group(4)] = label.group(1) + '.' + (label.group(2) or label.group(3))
wrong = ['%s says %s, patches %s' % (body, target, given.get(body)) for body, target in sorted(labels.items()) if given.get(body) != target]
need(len(labels) >= 21 and not wrong, 'every patch label names the game method its patch call is given (%d labels) %s' % (len(labels), wrong or ''))
need(not any('PatchAll(' in read(p) for p in SOURCES), 'every patch is put on by hand, never with PatchAll')

# The config editor's bounds and the settings-file check are the same declaration.
plugin = read('src/Plugin.cs')
world_scoped = ('MaxPressureKPa', 'ExternalHeatHalfLifeMinutes', 'MaxExternalOffsetKelvin',
                'GhgResponseScale', 'DensityResponseScale', 'AirlessAlbedo', 'TraceGasGathering', 'TraceGasLine',
                'StormFloorKelvin', 'StormCeilingKelvin')
for name in world_scoped:
    need(('Bounds(Limits.%s)' % name) in plugin, 'the %s config entry takes its range from Limits' % name)
    need(re.search(r'public static readonly Range %s = new Range\(' % name, read('src/Settings.cs')) is not None,
         'Limits declares a range for %s' % name)
need(('Limits.%s' % 'MaxPressureKPa') in read('src/Patching/Sidecar.cs'), 'the settings file is checked against Limits')
# The Celestial terraforming settings are declared once, each key with its default and range, in
# CelestialTuning.cs; the config entry, the settings file and the planet sync all take the range from there,
# and every key is in the settings reference and in the design's config table.
celestial = read('src/Comets/CelestialTuning.cs')
celestial_keys = re.findall(r'new CelestialSetting\(\d+,\s*"(\w+)"', celestial)
need(len(celestial_keys) >= 1 and len(set(celestial_keys)) == len(celestial_keys), 'the Celestial terraforming keys are declared once each %s' % celestial_keys)
need('Comets.CelestialSettings.All' in plugin and 'Bounds(one.Range)' in plugin, 'every Celestial terraforming config entry takes its range from its one declaration')
need('Recorded(value, setting.Range' in read('src/Patching/Sidecar.cs'), 'the settings file checks every Celestial terraforming value against its declared range')
need('setting.Range.Holds(' in read('src/Sync.cs'), "the planet sync checks every host's Celestial terraforming value against its declared range")
settings_doc = read('docs/SETTINGS.md')
rockets_doc = read('docs/COMET-ROCKETS.md')
for key in celestial_keys:
    need(('| Celestial terraforming | %s |' % key) in settings_doc, 'docs/SETTINGS.md lists %s' % key)
    need(('| %s |' % key) in rockets_doc, "docs/COMET-ROCKETS.md's config table derives %s" % key)
need('to be derived' not in rockets_doc, "docs/COMET-ROCKETS.md's config table has no default left to be derived")

sys.path.insert(0, os.path.join('tools', 'ci'))
from repo_files import has_git, repo_files                        # noqa: E402
GIT = has_git()
if not GIT:
    print('note  no git here: the files are found by walking the tree, and whether an ignored file was added is not checked')
tracked = repo_files()
tracked_set = set(tracked)

# ---- links and shipped files ----------------------------------------------------------------------------
for folder, _, files in os.walk('.'):
    if any(part in folder for part in ('.git', 'package', 'reference', 'bin', 'obj')):
        continue
    for name in files:
        path = os.path.join(folder, name)
        if name.endswith('.md') and os.path.normpath(path).replace('\\', '/').lstrip('./') in tracked_set:
            for target in re.findall(r'\]\((?!https?://|#)([^)#]+)', read(path)):
                need(os.path.exists(os.path.normpath(os.path.join(folder, target))), '%s links to %s' % (path, target))
for shipped in re.findall(r"Copy-Item \(Join-Path \$root '([^']+)'\)", read('build.ps1')):
    need(os.path.exists(shipped.replace('\\', '/').rstrip('*').rstrip('/')), 'build.ps1 ships %s, which exists' % shipped)

# ---- hygiene ------------------------------------------------------------------------------------------
bad = [f for f in tracked if re.search(r'(gamedata\.json|\.dll|\.pdb|\.exe|Assembly-CSharp)$|/decompile/|^reference/', f)]
need(not bad, 'no game data, binaries or decompiled code are tracked %s' % (bad or ''))
# Anything git is told to ignore or exclude locally must not have been added by force.
if GIT:
    ignored = subprocess.run(['git', 'ls-files', '-i', '-c', '--exclude-standard'], capture_output=True, text=True).stdout.split()
    need(not ignored, 'nothing that is ignored or locally excluded is tracked %s' % (ignored or ''))
# --tree looks at the files alone: five commits of the published history carry another address, and no change can mend those.
if '--tree' not in sys.argv[1:]:
    need(GIT, 'git is here to tell whose the commits are (--tree leaves them out)')
    if GIT:
        authors = set(subprocess.run(['git', 'log', '--all', '--format=%ae%n%ce'], capture_output=True, text=True).stdout.split())
        strangers = sorted(a for a in authors if not a.endswith('@users.noreply.github.com') and a != 'noreply' + '@github.com')
        need(not strangers, 'every commit is authored and committed with a noreply address %s' % (strangers or ''))
leaks = []
for f in tracked:
    if f and os.path.isfile(f) and not f.lower().endswith(('.png', '.jpg', '.ico')):
        try:
            text = read(f)
        except (UnicodeDecodeError, OSError):
            continue
        found = re.findall(r'([A-Za-z0-9._%+-]+)@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)', text)
        if any(user != 'noreply' and not domain.endswith(('users.noreply.github.com', 'example.com')) for user, domain in found):
            leaks.append(f)
need(not leaks, 'no personal email address in tracked files %s' % (leaks or ''))

# ---- the census can only be trusted if its patterns really match ----------------------------------------
# A shell once turned every \b in a pattern into a backspace character; the patterns then matched
# nothing and a closure pass reported "no new sites" that was simply false.
sys.path.insert(0, os.path.join('tools', 'census'))
import census                                                     # noqa: E402
need(not any(ord(c) < 32 for pattern in census.SYMBOLS for c in pattern), 'census patterns hold no control characters')
SAMPLES = (
    'PlanetaryAtmosphereSimulation.GiveToGlobal(mix);', 'GlobalGasMix tank', 'x.SampleGlobalAtmosphere(grid)',
    'PAS.ReadOnlyGlobal(grid)', 'c.CloneGlobalAtmosphere(grid, 0L)', 'if (a.IsGlobalAtmosphere)',
    'Mode == AtmosphereHelper.AtmosphereMode.Global', 'base.WorldAtmosphere.Add(m)', 'GlobalAtmosphereLiquid.IsRendered',
    'TerraForming.GetGhgIndex(t)', 'GlobalAtmosphereData data', 'e.TemperatureOffset.GetOffset(angle)',
    'GlobalTemperatureCurveOffset o', 'ExternalInputEnergyOffset += e', 'LatentEnergyOffset += e',
    'IsInSpaceAtmosphere(grid)', 'AtmosphericsController.ReadonlyGlobalAtmosphere(g)', 'SetWorldAtmosphere();',
    'if (BreathingAtmosphere == null)', 'SoilingAtmosphere.Add(m)', 'GetBurningAtmosphere()', 'ScannedAtmosphere.Pressure',
    'FindAtmosphere(grid)', 'GetInputAtmos()', '_worldAtmosphere.GasMixture', '_mixingAtmos[i]', 'thing.Smelt(atmosphere)',
    'base.GridController.AtmosphericsController.HasAtmosphere(grid)',
    '_globalGasMix.ToInstancedGasMixture();', 'PlanetaryAtmosphereSimulation.GetGlobalGasMixCopy(AtmosphereHelper.MatterState.All)',
)
missed = [text for text in SAMPLES if not census.PATTERN.search(text)]
need(not missed, 'every census symbol matches its sample %s' % (missed or ''))
unused = [p_ for p_ in census.SYMBOLS if not any(re.search(p_, text) for text in SAMPLES)]
need(not unused, 'every census pattern is exercised by a sample %s' % (unused or ''))

print()
print('%d problem(s)' % len(problems) if problems else 'all checks passed')
sys.exit(1 if problems else 0)
